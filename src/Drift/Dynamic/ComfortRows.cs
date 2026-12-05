using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Drift.Widgets;

namespace Drift.Dynamic;

/// <summary>Small helpers shared by the rows below so they look like the rest of Dynamic Studio.</summary>
internal static class RowKit
{
    public static CheckBox Check(string text)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 3, 0, 3) };
        box.SetResourceReference(Control.ForegroundProperty, "Text");
        return box;
    }

    public static TextBlock Note()
    {
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 4) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return note;
    }

    public static TextBlock Label(string text)
    {
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        return label;
    }
}

/// <summary>Dynamic Studio: the track change popup (on or off, and how long the Island stays open).</summary>
internal sealed class TrackPopupRow : StackPanel
{
    private readonly Func<IslandSettings> _settings;
    private readonly CheckBox _on = RowKit.Check("Open the Island for a few seconds when a new song starts");
    private readonly Slider _seconds = new() { Minimum = 2, Maximum = 20, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 150, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _secondsText = RowKit.Label("");
    private bool _loading;

    public TrackPopupRow(Func<IslandSettings> settings)
    {
        _settings = settings;
        Children.Add(_on);
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(RowKit.Label("Stays open"));
        row.Children.Add(_seconds);
        _secondsText.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(_secondsText);
        Children.Add(row);
        _on.Checked += OnChanged;
        _on.Unchecked += OnChanged;
        _seconds.ValueChanged += (_, _) => OnChanged(this, new RoutedEventArgs());
    }

    public void Reload()
    {
        _loading = true;
        try
        {
            IslandSettings s = _settings();
            _on.IsChecked = s.TrackPopupEnabled;
            _seconds.Value = s.TrackPopupSeconds;
            _secondsText.Text = s.TrackPopupSeconds + " s";
            _seconds.IsEnabled = s.TrackPopupEnabled;
        }
        finally
        {
            _loading = false;
        }
    }

    internal bool IsOn => _on.IsChecked == true;

    internal double SecondsShown => _seconds.Value;

    internal bool SecondsEnabled => _seconds.IsEnabled;

    /// <summary>Test hook: the same path the controls take.</summary>
    internal void ApplyForTest(bool on, int seconds)
    {
        _on.IsChecked = on;
        _seconds.Value = seconds;
        OnChanged(this, new RoutedEventArgs());
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        IslandSettings s = _settings();
        s.TrackPopupEnabled = _on.IsChecked == true;
        s.TrackPopupSeconds = (int)Math.Round(_seconds.Value);
        _secondsText.Text = s.TrackPopupSeconds + " s";
        _seconds.IsEnabled = s.TrackPopupEnabled;
        IslandStore.Save(s);
    }
}

/// <summary>Dynamic Studio: Quiet Hours (a daily window with no popups and no extra visual effects).</summary>
internal sealed class QuietHoursRow : StackPanel
{
    private readonly Func<IslandSettings> _settings;
    private readonly Func<DateTime> _now;
    private readonly Action _effectsChanged;
    private readonly CheckBox _on = RowKit.Check("Quiet hours: no popups and no extra visual effects during these hours");
    private readonly TextBox _start = new() { Width = 64, Padding = new Thickness(4, 2, 4, 2) };
    private readonly TextBox _end = new() { Width = 64, Padding = new Thickness(4, 2, 4, 2) };
    private readonly CheckBox _popups = RowKit.Check("No track popups");
    private readonly CheckBox _effects = RowKit.Check("No edge glow, floating visualizer or Island visualizer strip");
    private readonly TextBlock _note = RowKit.Note();
    private bool _loading;

    public QuietHoursRow(Func<IslandSettings> settings, Func<DateTime>? now = null, Action? effectsChanged = null)
    {
        _settings = settings;
        _now = now ?? (() => DateTime.Now);
        _effectsChanged = effectsChanged ?? (() => Audio.VisualizerModes.Shared.EffectsChanged());
        Children.Add(_on);
        var times = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        times.Children.Add(RowKit.Label("From"));
        times.Children.Add(_start);
        var to = RowKit.Label("to");
        to.Margin = new Thickness(12, 0, 8, 0);
        times.Children.Add(to);
        times.Children.Add(_end);
        var hint = RowKit.Label("(24-hour, like 22:00)");
        hint.Margin = new Thickness(12, 0, 0, 0);
        times.Children.Add(hint);
        Children.Add(times);
        Children.Add(_popups);
        Children.Add(_effects);
        Children.Add(_note);
        _on.Checked += Save;
        _on.Unchecked += Save;
        _popups.Checked += Save;
        _popups.Unchecked += Save;
        _effects.Checked += Save;
        _effects.Unchecked += Save;
        _start.LostFocus += Save;
        _end.LostFocus += Save;
    }

    public void Reload()
    {
        _loading = true;
        try
        {
            QuietHoursSettings q = _settings().QuietHours;
            _on.IsChecked = q.Enabled;
            _start.Text = q.Start;
            _end.Text = q.End;
            _popups.IsChecked = q.MutePopups;
            _effects.IsChecked = q.MuteEffects;
        }
        finally
        {
            _loading = false;
        }

        ShowStatus("");
    }

    internal string NoteText => _note.Text;

    internal string StartText => _start.Text;

    internal string EndText => _end.Text;

    /// <summary>Test hook: types the times and switches, then takes the same path as leaving a box.</summary>
    internal bool ApplyForTest(bool on, string start, string end, bool mutePopups = true, bool muteEffects = true)
    {
        _loading = true; // setting the controls must not save once per control
        try
        {
            _on.IsChecked = on;
            _start.Text = start;
            _end.Text = end;
            _popups.IsChecked = mutePopups;
            _effects.IsChecked = muteEffects;
        }
        finally
        {
            _loading = false;
        }

        return Commit();
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        if (!_loading) Commit();
    }

    /// <summary>Saves the values when the two times are valid; otherwise says what is wrong and keeps the old ones.</summary>
    private bool Commit()
    {
        IslandSettings s = _settings();
        QuietHoursSettings q = s.QuietHours;
        if (!QuietHours.TryParse(_start.Text, out TimeSpan start) || !QuietHours.TryParse(_end.Text, out TimeSpan end))
        {
            ShowStatus("Write both times as hours and minutes in 24-hour form, for example 22:00 and 07:00. The old times are kept.");
            return false;
        }

        q.Enabled = _on.IsChecked == true;
        q.Start = QuietHours.Format(start);
        q.End = QuietHours.Format(end);
        q.MutePopups = _popups.IsChecked == true;
        q.MuteEffects = _effects.IsChecked == true;
        _loading = true;
        try
        {
            _start.Text = q.Start;
            _end.Text = q.End;
        }
        finally
        {
            _loading = false;
        }

        IslandStore.Save(s);
        _effectsChanged(); // the glow follows at once
        ShowStatus(start == end ? "Start and end are the same time, so there are no quiet hours." : "");
        return true;
    }

    private void ShowStatus(string problem)
    {
        if (problem.Length > 0)
        {
            _note.Text = problem;
            return;
        }

        QuietHoursSettings q = _settings().QuietHours;
        bool quiet = QuietHours.IsActive(q, _now().TimeOfDay);
        _note.Text = !q.Enabled ? "Quiet hours are off." : quiet ? $"Quiet right now (until {q.End})." : $"Not quiet right now. Quiet from {q.Start} to {q.End}.";
    }
}

/// <summary>Dynamic Studio: Focus Mode (one click on, widgets and ambient visuals chosen here, a focus timer).</summary>
internal sealed class FocusModeRow : StackPanel
{
    private const string BuiltIn = "Clock and timer (built in)";
    private readonly Func<IslandSettings> _settings;
    private readonly Func<FocusMode> _focus;
    private readonly Func<IReadOnlyList<WidgetLayout>> _layouts;
    private readonly Button _toggle = new() { Padding = new Thickness(14, 5, 14, 5), MinWidth = 170, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 6) };
    private readonly Slider _minutes = new() { Minimum = FocusModeSettings.MinMinutes, Maximum = 120, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 150, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _minutesText = RowKit.Label("");
    private readonly ComboBox _layout = new() { MinWidth = 180 };
    private readonly CheckBox _addTimer = RowKit.Check("Add a focus timer when this layout has none");
    private readonly CheckBox _hideIsland = RowKit.Check("Hide the Dynamic Island and its popups");
    private readonly CheckBox _ambient = RowKit.Check("Ambient visuals: keep the edge glow and floating visualizer on, dimmed");
    private readonly Slider _ambientStrength = new() { Minimum = 10, Maximum = 80, TickFrequency = 5, IsSnapToTickEnabled = true, Width = 150, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _endWhenDone = RowKit.Check("End Focus Mode by itself when the timer runs out");
    private readonly TextBlock _note = RowKit.Note();
    private readonly List<string> _layoutIds = new();
    private bool _loading;

    public FocusModeRow(Func<IslandSettings> settings, Func<FocusMode>? focus = null, Func<IReadOnlyList<WidgetLayout>>? layouts = null)
    {
        _settings = settings;
        _focus = focus ?? (() => FocusMode.Shared);
        _layouts = layouts ?? (() => WidgetStore.Load().Layouts);
        _toggle.Click += (_, _) => Toggle();
        Children.Add(_toggle);

        AddRow("Focus time", _minutes, _minutesText);
        AddRow("Widgets shown", _layout);
        Children.Add(_addTimer);
        Children.Add(_hideIsland);
        Children.Add(_ambient);
        AddRow("Ambient strength", _ambientStrength);
        Children.Add(_endWhenDone);
        Children.Add(_note);

        _minutes.ValueChanged += (_, _) => Save();
        _layout.SelectionChanged += (_, _) => Save();
        _ambientStrength.ValueChanged += (_, _) => Save();
        foreach (CheckBox c in new[] { _addTimer, _hideIsland, _ambient, _endWhenDone })
        {
            c.Checked += (_, _) => Save();
            c.Unchecked += (_, _) => Save();
        }

        Loaded += (_, _) => _focus().Changed += Follow;
        Unloaded += (_, _) => _focus().Changed -= Follow;
    }

    private void AddRow(string label, params UIElement[] controls)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        var l = RowKit.Label(label);
        l.MinWidth = 110;
        row.Children.Add(l);
        foreach (UIElement c in controls) row.Children.Add(c);
        Children.Add(row);
    }

    private void Follow() => Dispatcher.BeginInvoke(new Action(ShowState));

    public void Reload()
    {
        _loading = true;
        try
        {
            FocusModeSettings f = _settings().Focus;
            _minutes.Value = f.Minutes;
            _layout.Items.Clear();
            _layoutIds.Clear();
            _layout.Items.Add(BuiltIn);
            _layoutIds.Add("");
            foreach (WidgetLayout l in _layouts())
            {
                _layout.Items.Add(l.Name);
                _layoutIds.Add(l.Id);
            }

            int at = _layoutIds.IndexOf(f.LayoutId);
            _layout.SelectedIndex = at < 0 ? 0 : at;
            _addTimer.IsChecked = f.AddTimer;
            _hideIsland.IsChecked = f.HideIsland;
            _ambient.IsChecked = f.KeepAmbient;
            _ambientStrength.Value = Math.Round(f.AmbientOpacity * 100);
            _endWhenDone.IsChecked = f.EndWhenTimerEnds;
        }
        finally
        {
            _loading = false;
        }

        ShowState();
    }

    internal string ButtonText => _toggle.Content as string ?? "";

    internal string NoteText => _note.Text;

    internal IReadOnlyList<string> LayoutNames => _layout.Items.Cast<string>().ToList();

    internal void Toggle()
    {
        _focus().Toggle();
        ShowState();
    }

    /// <summary>Test hook: chooses the layout by name (the same path as the list).</summary>
    internal void ChooseLayoutForTest(string name)
    {
        _layout.SelectedItem = name;
        Save();
    }

    internal void SetForTest(int minutes, bool hideIsland, bool ambient, double strengthPercent, bool end, bool addTimer)
    {
        _loading = true;
        try
        {
            _minutes.Value = minutes;
            _hideIsland.IsChecked = hideIsland;
            _ambient.IsChecked = ambient;
            _ambientStrength.Value = strengthPercent;
            _endWhenDone.IsChecked = end;
            _addTimer.IsChecked = addTimer;
        }
        finally
        {
            _loading = false;
        }

        Save();
    }

    private void Save()
    {
        if (_loading) return;
        IslandSettings s = _settings();
        FocusModeSettings f = s.Focus;
        f.Minutes = (int)Math.Round(_minutes.Value);
        f.LayoutId = _layout.SelectedIndex >= 0 && _layout.SelectedIndex < _layoutIds.Count ? _layoutIds[_layout.SelectedIndex] : "";
        f.AddTimer = _addTimer.IsChecked == true;
        f.HideIsland = _hideIsland.IsChecked == true;
        f.KeepAmbient = _ambient.IsChecked == true;
        f.AmbientOpacity = _ambientStrength.Value / 100.0;
        f.EndWhenTimerEnds = _endWhenDone.IsChecked == true;
        f.Normalize();
        _minutesText.Text = f.Minutes + " min";
        _ambientStrength.IsEnabled = f.KeepAmbient;
        IslandStore.Save(s);
        _focus().SettingsEdited();
    }

    private void ShowState()
    {
        FocusMode focus = _focus();
        FocusModeSettings f = _settings().Focus;
        _minutesText.Text = f.Minutes + " min";
        _ambientStrength.IsEnabled = f.KeepAmbient;
        _toggle.Content = focus.Active ? "End Focus Mode" : "Start Focus Mode";
        _note.Text = focus.Active
            ? $"Focus Mode is on. About {Math.Ceiling(focus.Remaining.TotalMinutes).ToString(CultureInfo.InvariantCulture)} minute(s) left."
            : "Starts from here, from Drift's tray menu (Focus Mode), or from the button above. Your own layouts and settings are never changed: everything comes back when it ends.";
    }
}
