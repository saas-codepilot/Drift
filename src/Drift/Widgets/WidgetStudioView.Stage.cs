using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Drift.Widgets;

internal sealed partial class WidgetStudioView
{
    // ---------------------------------------------------------------- stage

    private void FitStage()
    {
        double aspect = _monitors.Count == 0 ? 16.0 / 9.0 : _monitors[Math.Clamp(_stageMonitor, 0, _monitors.Count - 1)].AspectRatio;
        (double W, double H)? fit = StageFit.Compute(_stageArea.ActualWidth, _stageArea.ActualHeight, aspect);
        if (fit is null) return;
        if (StageFit.NeedsResize(_stage.Width, _stage.Height, fit.Value.W, fit.Value.H))
        {
            _stage.Width = fit.Value.W;
            _stage.Height = fit.Value.H;
            DrawStage();
            UpdateSelectionVisuals();
        }
    }

    private void DrawStage()
    {
        if (double.IsNaN(_stage.Width) || _stage.Width < 20) return;
        // The editor draws every widget in the layout (hidden ones faded) with the same code the screen saver uses.
        _host.Show(CurrentLayout.Widgets.OrderBy(w => w.ZIndex).ToList(), _stage.Width, _stage.Height);
        foreach (WidgetConfig w in CurrentLayout.Widgets)
        {
            if (!w.Visible && _host.ElementOf(w.Id) is { } el) el.Opacity = 0.2;
        }
    }

    private void UpdateSelectionVisuals()
    {
        WidgetConfig? w = Selected;
        double sw = _stage.Width, sh = _stage.Height;
        bool show = w is not null && !double.IsNaN(sw) && sw > 20;
        _selection.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        foreach (Rectangle h in _handles) h.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || w is null) return;

        RectF r = w.Rect;
        _selection.Width = r.W * sw;
        _selection.Height = r.H * sh;
        Canvas.SetLeft(_selection, r.X * sw);
        Canvas.SetTop(_selection, r.Y * sh);
        PlaceHandle(0, r.X * sw, r.Y * sh);
        PlaceHandle(1, r.Right * sw, r.Y * sh);
        PlaceHandle(2, r.X * sw, r.Bottom * sh);
        PlaceHandle(3, r.Right * sw, r.Bottom * sh);
    }

    private void PlaceHandle(int i, double x, double y)
    {
        Canvas.SetLeft(_handles[i], x - 5);
        Canvas.SetTop(_handles[i], y - 5);
    }

    private void OnStageDown(object sender, MouseButtonEventArgs e)
    {
        _stage.Focus();
        Point p = e.GetPosition(_stage);
        double fx = p.X / _stage.Width, fy = p.Y / _stage.Height;
        WidgetConfig? sel = Selected;
        if (sel is not null && LayoutMath.HandleAt(sel.Rect, fx, fy, 9 / _stage.Width, 9 / _stage.Height) is { } handle)
        {
            _drag = Drag.Resize;
            _handle = handle;
        }
        else
        {
            WidgetConfig? hit = LayoutMath.HitTest(CurrentLayout.Widgets, fx, fy);
            if (hit is null)
            {
                _selectedId = null;
                _loading = true;
                _list.SelectedItem = null;
                _loading = false;
                SyncProperties();
                UpdateSelectionVisuals();
                return;
            }

            if (hit.Id != _selectedId)
            {
                _selectedId = hit.Id;
                _loading = true;
                foreach (ListBoxItem item in _list.Items) if ((string)item.Tag == hit.Id) _list.SelectedItem = item;
                _loading = false;
                SyncProperties();
                UpdateSelectionVisuals();
            }

            _drag = Drag.Move;
        }

        _dragStart = p;
        _rectStart = Selected!.Rect;
        _dragChanged = false;
        _stage.CaptureMouse();
        e.Handled = true;
    }

    private void OnStageMove(object sender, MouseEventArgs e)
    {
        Point p = e.GetPosition(_stage);
        WidgetConfig? w = Selected;
        if (_drag == Drag.None || w is null)
        {
            if (w is not null && LayoutMath.HandleAt(w.Rect, p.X / _stage.Width, p.Y / _stage.Height, 9 / _stage.Width, 9 / _stage.Height) is { } h)
            {
                _stage.Cursor = h is ResizeHandle.TopLeft or ResizeHandle.BottomRight ? Cursors.SizeNWSE : Cursors.SizeNESW;
            }
            else
            {
                _stage.Cursor = LayoutMath.HitTest(CurrentLayout.Widgets, p.X / _stage.Width, p.Y / _stage.Height) is not null ? Cursors.SizeAll : Cursors.Arrow;
            }

            return;
        }

        double dx = (p.X - _dragStart.X) / _stage.Width;
        double dy = (p.Y - _dragStart.Y) / _stage.Height;
        if (!_dragChanged && Math.Abs(dx) * _stage.Width < 2 && Math.Abs(dy) * _stage.Height < 2) return;
        if (!_dragChanged)
        {
            _history.Checkpoint(_s);
            _dragChanged = true;
        }

        var others = CurrentLayout.Widgets.Where(x => x.Id != w.Id && x.Visible).Select(x => x.Rect).ToList();
        if (_drag == Drag.Move)
        {
            bool noSnap = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            var moved = new RectF(_rectStart.X + dx, _rectStart.Y + dy, _rectStart.W, _rectStart.H);
            SnapResult snap = noSnap ? new SnapResult(LayoutMath.Clamp(moved), Array.Empty<double>(), Array.Empty<double>()) : LayoutMath.SnapMove(LayoutMath.Clamp(moved), others, 8 / _stage.Width);
            w.SetRect(snap.Rect);
            ShowGuides(snap);
        }
        else
        {
            w.SetRect(LayoutMath.Resize(_rectStart, _handle, dx, dy));
            ShowGuides(null);
        }

        w.Anchor = WidgetAnchor.Custom;
        _host.Reposition(w);
        UpdateSelectionVisuals();
    }

    private void OnStageUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag == Drag.None) return;
        _drag = Drag.None;
        _stage.ReleaseMouseCapture();
        ShowGuides(null);
        if (_dragChanged)
        {
            // A resize changes the box but the text scales to fit it, so redraw once at the end.
            DrawStage();
            SyncProperties();
            UpdateSelectionVisuals();
            Persist();
            _undo.IsEnabled = _history.CanUndo;
            _redo.IsEnabled = _history.CanRedo;
        }
    }

    private void ShowGuides(SnapResult? snap)
    {
        double sw = _stage.Width, sh = _stage.Height;
        if (snap is { VerticalGuides.Count: > 0 } sv)
        {
            _guideV.X1 = _guideV.X2 = sv.VerticalGuides[0] * sw;
            _guideV.Y1 = 0;
            _guideV.Y2 = sh;
            _guideV.Visibility = Visibility.Visible;
        }
        else
        {
            _guideV.Visibility = Visibility.Collapsed;
        }

        if (snap is { HorizontalGuides.Count: > 0 } sh2)
        {
            _guideH.Y1 = _guideH.Y2 = sh2.HorizontalGuides[0] * sh;
            _guideH.X1 = 0;
            _guideH.X2 = sw;
            _guideH.Visibility = Visibility.Visible;
        }
        else
        {
            _guideH.Visibility = Visibility.Collapsed;
        }
    }

    private void OnStageKey(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (ctrl && e.Key == Key.Z)
        {
            DoUndo();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.Y)
        {
            DoRedo();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete)
        {
            RemoveSelected();
            e.Handled = true;
            return;
        }

        WidgetConfig? w = Selected;
        if (w is null) return;
        double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.01 : 0.002;
        double dx = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0;
        double dy = e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0;
        if (dx == 0 && dy == 0) return;
        _history.Checkpoint(_s, "nudge");
        MoveTo(w, x: w.X + dx, y: w.Y + dy);
        _host.Reposition(w);
        UpdateSelectionVisuals();
        SyncProperties();
        Persist();
        e.Handled = true;
    }
}
