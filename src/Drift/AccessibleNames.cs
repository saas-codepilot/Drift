using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace Drift;

/// <summary>
/// Gives every button, slider, list and text box a name that screen readers (Narrator, NVDA) can read. Most of Drift's views are built in code with icon
/// buttons (a Segoe MDL2 glyph), picture cards and unlabeled sliders: WPF then reports no name at all, or the private-use glyph character. When WPF can
/// already read a real text from the control, nothing is changed. Otherwise the name follows, in order, the control's tooltip, the readable text inside
/// it, or (text boxes only, where Drift keeps the placeholder there) its Tag; failing those, the text label just before it in the same panel is used as
/// its label. A button's Tag is never used: it often holds an internal id. The name is a live
/// binding, so a button whose tooltip changes (Play / Pause) is read correctly afterwards too.
/// </summary>
internal static class AccessibleNames
{
    private static bool s_registered;
    private static int s_named;

    /// <summary>How many controls were given a name so far (for tests and diagnostics).</summary>
    internal static int Named => Volatile.Read(ref s_named);

    /// <summary>Called once when Drift starts: every such control that loads anywhere in the app is checked.</summary>
    public static void Register()
    {
        if (s_registered) return;
        s_registered = true;
        foreach (Type t in new[] { typeof(ButtonBase), typeof(Slider), typeof(ComboBox), typeof(TextBox), typeof(ListBox), typeof(PasswordBox) })
        {
            EventManager.RegisterClassHandler(t, FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
            {
                if (sender is FrameworkElement f) Ensure(f);
            }));
        }
    }

    /// <summary>The text WPF itself reads for this control when nothing else is set, or null.</summary>
    internal static string? OwnText(FrameworkElement f) => f is ContentControl cc ? TextOf(cc.Content) : null;

    private static string? TextOf(object? content) => content switch
    {
        string s => s,
        TextBlock tb => tb.Text,
        AccessText at => at.Text,
        _ => null,
    };

    /// <summary>True for text a person can read: at least one letter or digit that is not an icon-font glyph (Unicode private use area).</summary>
    internal static bool Readable(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Any(c => char.IsLetterOrDigit(c) && !(c >= '' && c <= ''));

    /// <summary>Gives <paramref name="f"/> a readable name when it has none. Safe to call more than once.</summary>
    internal static void Ensure(FrameworkElement f)
    {
        if (Readable(AutomationProperties.GetName(f)) || BindingOperations.IsDataBound(f, AutomationProperties.NameProperty)) return;
        if (Readable(OwnText(f))) return; // WPF reads the button's own text
        if (AutomationProperties.GetLabeledBy(f) is not null) return;

        var name = new MultiBinding { Converter = FirstReadable.Instance };
        name.Bindings.Add(new Binding(nameof(FrameworkElement.ToolTip)) { RelativeSource = RelativeSource.Self });
        name.Bindings.Add(f is ContentControl ? new Binding(nameof(ContentControl.Content)) { RelativeSource = RelativeSource.Self } : new Binding { Source = "" });
        name.Bindings.Add(f is TextBox ? new Binding(nameof(FrameworkElement.Tag)) { RelativeSource = RelativeSource.Self } : new Binding { Source = "" });
        BindingOperations.SetBinding(f, AutomationProperties.NameProperty, name);
        Interlocked.Increment(ref s_named);

        if (!Readable(AutomationProperties.GetName(f)) && LabelBefore(f) is { } label) AutomationProperties.SetLabeledBy(f, label);
    }

    /// <summary>A text label directly before the control in the same panel ("Start after" [box] "minutes"), if there is one.</summary>
    private static TextBlock? LabelBefore(FrameworkElement f)
    {
        if (f.Parent is not Panel panel) return null;
        int at = panel.Children.IndexOf(f);
        for (int i = at - 1; i >= 0; i--)
        {
            if (panel.Children[i] is TextBlock tb && Readable(tb.Text)) return tb;
            if (panel.Children[i] is Control) return null; // another control in between: that label is not this one's
        }

        return null;
    }

    /// <summary>All readable text inside a piece of content (a button made of an icon and a caption, for example), joined by spaces.</summary>
    internal static string TextInside(object? content)
    {
        if (TextOf(content) is { } direct) return Readable(direct) ? direct.Trim() : "";
        if (content is not DependencyObject root) return "";
        var parts = new List<string>();
        void Walk(DependencyObject d)
        {
            if (d is TextBlock tb && Readable(tb.Text)) parts.Add(tb.Text.Trim());
            foreach (object child in LogicalTreeHelper.GetChildren(d))
            {
                if (child is DependencyObject c) Walk(c);
            }
        }

        Walk(root);
        return string.Join(" ", parts);
    }

    private sealed class FirstReadable : IMultiValueConverter
    {
        public static readonly FirstReadable Instance = new();

        // values: the tooltip, the content (or ""), the placeholder (or "").
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            string? tip = values.ElementAtOrDefault(0) switch
            {
                string s => s,
                ToolTip { Content: string s } => s,
                _ => null,
            };
            if (Readable(tip)) return tip!.Trim();
            string inside = TextInside(values.ElementAtOrDefault(1));
            if (inside.Length > 0) return inside;
            return values.ElementAtOrDefault(2) is string placeholder && Readable(placeholder) ? placeholder.Trim() : "";
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
