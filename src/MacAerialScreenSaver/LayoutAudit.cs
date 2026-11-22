using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace MacAerialScreenSaver;

/// <summary>
/// Finds layout glitches in a live window: controls that run past the right edge of the area they are shown in (so they are cut off), and one-line text
/// that is wider than the room it was given. Scrollable areas are respected: something inside a horizontal scroller is allowed to be wide.
/// Used by the /tabtest check (which opens the real window at several sizes) and by the unit tests.
/// </summary>
internal static class LayoutAudit
{
    public static List<string> Find(FrameworkElement root)
    {
        var issues = new List<string>();
        if (root.ActualWidth <= 0) return issues;
        Walk(root, root, issues);
        return issues;
    }

    private static void Walk(DependencyObject node, FrameworkElement root, List<string> issues)
    {
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(node, i);
            if (child is FrameworkElement fe)
            {
                if (fe.Visibility != Visibility.Visible || fe.ActualWidth <= 0 || fe.ActualHeight <= 0) continue;
                Check(fe, root, issues);
                // Parts that draw or scroll on their own, and scaled previews, are not audited from the inside.
                if (fe is ScrollBar or TextBoxBase or ComboBox or Viewbox or Slider or ProgressBar or Image or PasswordBox) continue;
            }

            Walk(child, root, issues);
        }
    }

    private static void Check(FrameworkElement fe, FrameworkElement root, List<string> issues)
    {
        if (issues.Count >= 40) return;
        double limit = Limit(fe, root, out FrameworkElement? scope);
        if (!double.IsPositiveInfinity(limit) && scope is not null)
        {
            Rect r = fe.TransformToAncestor(scope).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
            if (r.Right > limit + 1) issues.Add($"runs past the edge: {Describe(fe)} right={r.Right:0} limit={limit:0}");
        }

        if (fe is TextBlock tb && tb.TextWrapping == TextWrapping.NoWrap && tb.TextTrimming == TextTrimming.None && !string.IsNullOrEmpty(tb.Text) && !tb.Text.Contains('\n'))
        {
            // a little slack: the measuring routine and the real text renderer differ by a pixel or two
            double natural = NaturalWidth(tb) + tb.Padding.Left + tb.Padding.Right;
            if (natural > tb.ActualWidth * 1.03 + 2) issues.Add($"text cut off: {Describe(fe)} needs {natural:0} has {tb.ActualWidth:0}");
        }
    }

    private static double Limit(FrameworkElement fe, FrameworkElement root, out FrameworkElement? scope)
    {
        DependencyObject? d = VisualTreeHelper.GetParent(fe);
        bool inContent = false;
        while (d is not null && !ReferenceEquals(d, root))
        {
            if (d is ScrollContentPresenter) inContent = true;
            if (d is ScrollViewer sv && inContent) // a scroll bar or the scroller's own frame is not content, so it is not held to the viewport
            {
                scope = sv;
                if (sv.HorizontalScrollBarVisibility is ScrollBarVisibility.Auto or ScrollBarVisibility.Visible) return double.PositiveInfinity; // it can be scrolled sideways
                return sv.ViewportWidth > 0 ? sv.ViewportWidth : sv.ActualWidth;
            }

            d = VisualTreeHelper.GetParent(d);
        }

        scope = root;
        return root.ActualWidth;
    }

    private static double NaturalWidth(TextBlock tb)
    {
        var text = new FormattedText(
            tb.Text, CultureInfo.CurrentUICulture, tb.FlowDirection,
            new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch), tb.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(tb).PixelsPerDip);
        return text.WidthIncludingTrailingWhitespace;
    }

    private static string Describe(FrameworkElement fe)
    {
        string text = fe switch
        {
            TextBlock t => t.Text,
            ContentControl c => c.Content as string ?? (c.Content as TextBlock)?.Text ?? "",
            _ => "",
        };
        if (text.Length > 60) text = text[..60] + "…";
        string name = fe.Name.Length > 0 ? " #" + fe.Name : "";
        // The nearest named ancestor says which part of the screen it is in.
        DependencyObject? p = VisualTreeHelper.GetParent(fe);
        string where = "";
        while (p is not null)
        {
            if (p is FrameworkElement pf && pf.Name.Length > 0) { where = " in " + pf.Name; break; }
            p = VisualTreeHelper.GetParent(p);
        }

        return $"{fe.GetType().Name}{name}{where} \"{text}\"";
    }
}
