using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Drift.Widgets;

internal sealed partial class WidgetStudioView
{
    // The property-panel rows (text, slider, combo, colour, check) that the inspector is built from.
    private void AddText(string label, Func<WidgetConfig, string> get, Action<WidgetConfig, string> set, Func<string, bool>? valid, Func<WidgetConfig, bool> enabled, string hint, bool multiline = false)
    {
        var box = new TextBox();
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.MinHeight = 80;
            box.MaxHeight = 160;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }

        void Commit()
        {
            if (_loading) return;
            string text = box.Text;
            if (valid is not null && !valid(text))
            {
                box.BorderBrush = Brushes.IndianRed;
                _status.Text = hint.Length > 0 ? hint : "That value is not valid.";
                return;
            }

            box.ClearValue(Border.BorderBrushProperty);
            _status.Text = "";
            Apply(w => set(w, text), null);
        }

        box.LostFocus += (_, _) => Commit();
        if (!multiline)
        {
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit();
            };
        }

        _sync.Add(w =>
        {
            string current = get(w);
            if (box.Text != current) box.Text = current;
            box.ClearValue(Border.BorderBrushProperty);
        });
        AddRow(label, box, enabled);
    }

    /// <summary>Text that wraps onto a second line in a narrow panel instead of running off its edge.</summary>
    private static TextBlock Wrapped(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static Button MakeButton(string text, Action click)
    {
        var b = new Button { Content = Wrapped(text), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 4, 10, 4) };
        b.Click += (_, _) => click();
        return b;
    }

    private void AddRow(string label, FrameworkElement control, Func<WidgetConfig, bool>? enabled)
    {
        var l = new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 2) };
        l.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _props.Children.Add(l);
        _props.Children.Add(control);
        _labels[control] = l;
        _enable.Add((control, enabled ?? (_ => true)));
    }

    private void AddSlider(string label, double min, double max, Func<WidgetConfig, double> get, Action<WidgetConfig, double> set, string format, string unit, Func<WidgetConfig, bool>? enabled = null)
    {
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = (max - min) / 200, LargeChange = (max - min) / 20 };
        System.Windows.Automation.AutomationProperties.SetName(slider, label); // the label is outside the small grid that holds the slider and its value
        var value = new TextBlock { Width = 62, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Medium, Margin = new Thickness(8, 0, 0, 0) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(value, 1);
        grid.Children.Add(slider);
        grid.Children.Add(value);
        slider.ValueChanged += (_, e) =>
        {
            value.Text = e.NewValue.ToString(format, System.Globalization.CultureInfo.CurrentCulture) + unit;
            if (_loading) return;
            Apply(w => set(w, e.NewValue), label);
        };
        slider.PreviewMouseUp += (_, _) => _history.Break();
        slider.LostKeyboardFocus += (_, _) => _history.Break();
        _sync.Add(w =>
        {
            slider.Value = Math.Clamp(get(w), min, max);
            value.Text = slider.Value.ToString(format, System.Globalization.CultureInfo.CurrentCulture) + unit;
        });
        AddRow(label, grid, enabled);
    }

    private void AddCombo<T>(string label, List<(string Text, T Value)> items, Func<WidgetConfig, T> get, Action<WidgetConfig, T> set, Func<WidgetConfig, bool>? enabled = null)
    {
        var box = new ComboBox();
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        foreach ((string text, T value) in items) box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not ComboBoxItem { Tag: T v }) return;
            Apply(w => set(w, v), null);
        };
        _sync.Add(w =>
        {
            T current = get(w);
            foreach (ComboBoxItem item in box.Items)
            {
                if (item.Tag is T t && EqualityComparer<T>.Default.Equals(t, current))
                {
                    box.SelectedItem = item;
                    return;
                }
            }

            box.SelectedIndex = -1;
        });
        AddRow(label, box, enabled);
    }

    private void AddFontCombo(List<string> fonts)
    {
        var box = new ComboBox { MaxDropDownHeight = 320 };
        System.Windows.Automation.AutomationProperties.SetName(box, "Font");
        foreach (string f in fonts) box.Items.Add(new ComboBoxItem { Content = f, Tag = f, FontFamily = new FontFamily(f) });
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not ComboBoxItem { Tag: string name }) return;
            Apply(w => w.FontFamily = name, null);
        };
        _sync.Add(w =>
        {
            ComboBoxItem? hit = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, w.FontFamily, StringComparison.OrdinalIgnoreCase));
            if (hit is null)
            {
                hit = new ComboBoxItem { Content = w.FontFamily + " (not installed here)", Tag = w.FontFamily };
                box.Items.Insert(0, hit);
            }

            box.SelectedItem = hit;
        });
        AddRow("Font", box, null);
    }

    private void AddCheck(string text, Func<WidgetConfig, bool> get, Action<WidgetConfig, bool> set, Func<WidgetConfig, bool>? enabled = null, bool always = false)
    {
        var check = new CheckBox { Content = Wrapped(text), Margin = new Thickness(0, 8, 0, 0) };
        check.Click += (_, _) =>
        {
            if (!_loading) Apply(w => set(w, check.IsChecked == true), null);
        };
        _sync.Add(w => check.IsChecked = get(w));
        _props.Children.Add(check);
        _enable.Add((check, enabled ?? (_ => true)));
    }

    private void AddColor(string label, Func<WidgetConfig, string> get, Action<WidgetConfig, string> set)
    {
        var field = new Appearance.ColorField("", "#FFFFFF") { HorizontalAlignment = HorizontalAlignment.Left };
        TextBox text = field.HexBox;

        void Commit(string hex)
        {
            if (_loading || !ColorText.TryParse(hex, out _, out _, out _, out _)) return;
            string normalized = ColorText.OrDefault(hex, "#FFFFFF");
            Apply(w => set(w, normalized), null);
        }

        text.TextChanged += (_, _) => Commit(text.Text);
        _sync.Add(w => text.Text = get(w));
        AddRow(label, field, null);
    }
}
