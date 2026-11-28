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
/// binding, so a button whose tooltip changes (Play / Pause) is read correctly afterwards too. Each window with controls calls <see cref="Watch"/>.
/// </summary>
internal static class AccessibleNames
{
    private static int s_named;

    /// <summary>How many controls were given a name so far (for tests and diagnostics).</summary>
    internal static int Named => Volatile.Read(ref s_named);

    /// <summary>Shortest time between two naming passes over one window.</summary>
    internal static readonly TimeSpan MinPassInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Keeps the controls in <paramref name="window"/> named, including ones added later (a tab opened, a list rebuilt). After layout settles, one pass
    /// at idle time looks at the window's controls; already-named ones are skipped at once, and passes are at least <see cref="MinPassInterval"/> apart.
    /// (A global Loaded hook is not enough: WPF raises Loaded only on elements that have Loaded handlers of their own, which plain buttons do not.)
    /// </summary>
    public static void Watch(Window window)
    {
        bool queued = false;
        DateTime last = DateTime.MinValue;
        void Queue()
        {
            if (queued) return;
            queued = true;
            TimeSpan wait = MinPassInterval - (DateTime.UtcNow - last);
            void Run()
            {
                queued = false;
                last = DateTime.UtcNow;
                try { Apply(window); } catch (Exception ex) { AppLog.Error("Naming controls for screen readers failed", ex); }
            }

            if (wait <= TimeSpan.Zero)
            {
                window.Dispatcher.BeginInvoke(new Action(Run), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
            else
            {
                var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle, window.Dispatcher) { Interval = wait };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    Run();
                };
                timer.Start();
            }
        }

        window.LayoutUpdated += (_, _) => Queue();
    }

    /// <summary>Names every button, slider, list and text box under <paramref name="root"/> that has no readable name yet.</summary>
    public static void Apply(DependencyObject root)
    {
        if (root is FrameworkElement f && f.TemplatedParent is null && f is ButtonBase or Slider or ComboBox or TextBox or ListBox or PasswordBox) Ensure(f);
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++) Apply(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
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
        !string.IsNullOrWhiteSpace(text) && text.Any(c => char.IsLetterOrDigit(c) && !(c >= '\uE000' && c <= '\uF8FF'));

    /// <summary>Gives <paramref name="f"/> a readable name when it has none. Safe to call more than once.</summary>
    internal static void Ensure(FrameworkElement f)
    {
        if (Readable(AutomationProperties.GetName(f)) || BindingOperations.IsDataBound(f, AutomationProperties.NameProperty)) return;
        if (Readable(OwnText(f))) return; // WPF reads the control's own text
        if (AutomationProperties.GetLabeledBy(f) is not null) return;

        string now = NameFor(f, f.ToolTip);
        if (!Readable(now))
        {
            if (LabelBefore(f) is { } label) AutomationProperties.SetLabeledBy(f, label);
            return;
        }

        // Live: the name follows the tooltip (a Play button becomes Pause), falling back to the text inside or the placeholder.
        BindingOperations.SetBinding(f, AutomationProperties.NameProperty,
            new Binding(nameof(FrameworkElement.ToolTip)) { RelativeSource = RelativeSource.Self, Converter = NameFromTip.Instance, ConverterParameter = f });
        if (!Readable(AutomationProperties.GetName(f)))
        {
            BindingOperations.ClearBinding(f, AutomationProperties.NameProperty); // never leave it nameless: use the name worked out now
            AutomationProperties.SetName(f, now);
        }

        Interlocked.Increment(ref s_named);
    }

    /// <summary>The name for a control: its tooltip text, else the readable text inside it, else (text boxes only) its placeholder; or "".</summary>
    internal static string NameFor(FrameworkElement f, object? tooltip)
    {
        string? tip = tooltip switch
        {
            string s => s,
            ToolTip { Content: string s } => s,
            _ => null,
        };
        if (Readable(tip)) return tip!.Trim();
        if (f is ContentControl cc && TextInside(cc.Content) is { Length: > 0 } inside) return inside;
        return f is TextBox && f.Tag is string placeholder && Readable(placeholder) ? placeholder.Trim() : "";
    }

    /// <summary>
    /// The visible buttons, sliders, lists and text boxes under <paramref name="root"/> that a screen reader would get no readable name for (parts of a
    /// control's own template are skipped: they are read as part of that control). Used by the /tabtest check.
    /// </summary>
    internal static List<string> Unnamed(DependencyObject root)
    {
        var found = new List<string>();
        void Walk(DependencyObject d)
        {
            if (d is FrameworkElement f && f.IsVisible && f.TemplatedParent is null && f is ButtonBase or Slider or ComboBox or TextBox or ListBox)
            {
                string name = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(f)?.GetName() ?? "";
                if (!Readable(name) && !(AutomationProperties.GetLabeledBy(f) is TextBlock label && Readable(label.Text)))
                    found.Add($"{f.GetType().Name} (tooltip: {f.ToolTip ?? "none"})");
            }

            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++) Walk(System.Windows.Media.VisualTreeHelper.GetChild(d, i));
        }

        Walk(root);
        return found;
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

    private sealed class NameFromTip : IValueConverter
    {
        public static readonly NameFromTip Instance = new();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            parameter is FrameworkElement f ? NameFor(f, value) : "";

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
