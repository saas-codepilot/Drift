using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Drift.Dynamic;

/// <summary>The Dynamic Studio controls for the play / pause shortcut: a switch, a recorder button, Reset and a line that says what happened.</summary>
internal sealed class PlayPauseShortcutRow : StackPanel
{
    private readonly Func<IslandSettings> _settings;
    private readonly CheckBox _on;
    private readonly Button _button;
    private readonly TextBlock _note;
    private bool _recording, _loading;

    public PlayPauseShortcutRow(Func<IslandSettings> settings)
    {
        _settings = settings;
        _on = new CheckBox { Content = new TextBlock { Text = "Use a global shortcut to play and pause the music", TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 3, 0, 3) };
        _on.SetResourceReference(Control.ForegroundProperty, "Text");
        _on.Checked += OnSwitched;
        _on.Unchecked += OnSwitched;
        Children.Add(_on);

        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        _button = new Button { MinWidth = 150, Padding = new Thickness(12, 4, 12, 4), ToolTip = "Click, then press the new shortcut. Esc cancels." };
        _button.Click += (_, _) => BeginRecording();
        _button.PreviewKeyDown += OnKey;
        _button.LostKeyboardFocus += (_, _) => EndRecording();
        var reset = new Button { Content = "Reset", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
        reset.Click += (_, _) => Show(PlayPauseShortcut.Change(_settings(), PlayPauseShortcuts.Default));
        row.Children.Add(_button);
        row.Children.Add(reset);
        Children.Add(row);

        _note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 4) };
        _note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Children.Add(_note);
    }

    /// <summary>Shows the saved values (called when the Studio loads or the settings change under it).</summary>
    public void Reload()
    {
        _loading = true;
        try
        {
            IslandSettings s = _settings();
            _on.IsChecked = s.PlayPauseShortcutEnabled;
            _button.Content = s.PlayPauseShortcut;
        }
        finally
        {
            _loading = false;
        }
    }

    internal string ShortcutText => _button.Content as string ?? "";

    internal string NoteText => _note.Text;

    /// <summary>Test hook: the same path a key press in the recorder takes.</summary>
    internal ShortcutResult ApplyForTest(ShortcutSpec spec)
    {
        ShortcutResult result = PlayPauseShortcut.Change(_settings(), spec);
        Show(result);
        return result;
    }

    private void OnSwitched(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Show(PlayPauseShortcut.SetEnabled(_settings(), _on.IsChecked == true));
    }

    private void BeginRecording()
    {
        _recording = true;
        _button.Content = "Press the new shortcut...";
        _button.Focus();
    }

    private void EndRecording()
    {
        if (!_recording) return;
        _recording = false;
        _button.Content = _settings().PlayPauseShortcut;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!_recording) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            EndRecording();
            return;
        }

        ShortcutSpec? spec = ShortcutSpec.FromKey(key, Keyboard.Modifiers);
        if (spec is null) return; // only modifier keys so far
        _recording = false;
        Show(PlayPauseShortcut.Change(_settings(), spec));
    }

    private void Show(ShortcutResult result)
    {
        _note.Text = result.Message;
        _note.SetResourceReference(TextBlock.ForegroundProperty, result.Ok ? "Muted" : "Danger");
        _button.Content = _settings().PlayPauseShortcut;
    }
}
