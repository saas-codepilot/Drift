using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Drift.Favourites;

/// <summary>The Favourites tab: the saved songs, what happened to each free-copy download, and the format and folder choice.</summary>
internal sealed class FavouritesView : Grid
{
    private static readonly string[] FormatLabels =
    {
        "Any (best available)", "OGG (audio)", "Opus (audio)", "MP3 (audio)", "FLAC (audio)", "WAV (audio)", "WebM (video)", "MP4 (video)",
    };

    private readonly FavouriteService _service;
    private readonly StackPanel _list = new();
    private readonly TextBlock _empty;
    private readonly CheckBox _auto = new(), _fallback = new();
    private readonly ComboBox _format = new();
    private readonly TextBox _folder = new();
    private bool _loading;
    private readonly TabControl _tabs = new();
    private readonly ScrollViewer _scroll = new();
    private readonly ComboBox _genreFilter = new();
    private string _moodFilter = "";
    private string _genreChoice = "";

    public FavouritesView(FavouriteService? service = null)
    {
        _service = service ?? FavouriteService.Shared;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Margin = new Thickness(20, 16, 20, 16);

        var head = new StackPanel();
        head.Children.Add(Text("Favourites", 20, FontWeights.SemiBold, "Text"));
        head.Children.Add(Wrap("Press the heart on the Dynamic Island while a song plays. The title and details are saved here, and Drift looks for a free copy to download. " +
            "Only freely licensed files (public domain, CC0, CC BY, CC BY-SA) from Wikimedia Commons and the Internet Archive are ever downloaded, each with a details file crediting the author. " +
            "Songs that are under copyright, which is most popular music, have no free copy: they simply stay in this list. Nothing is downloaded from YouTube, Spotify or other streaming services.", "Muted", new Thickness(0, 4, 0, 10)));

        _auto.Content = new TextBlock { Text = "Download a free copy automatically when I press the heart", TextWrapping = TextWrapping.Wrap };
        _auto.Click += (_, _) => Change(s => s.AutoDownload = _auto.IsChecked == true);
        head.Children.Add(_auto);

        var formatRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        formatRow.Children.Add(Label("Format"));
        foreach (string l in FormatLabels) _format.Items.Add(l);
        _format.MinWidth = 190;
        _format.SelectionChanged += (_, _) =>
        {
            if (!_loading && _format.SelectedIndex >= 0) Change(s => s.Format = FavouriteSettings.Formats[_format.SelectedIndex]);
        };
        formatRow.Children.Add(_format);
        _fallback.Content = new TextBlock { Text = "If that format doesn't exist, take another one", TextWrapping = TextWrapping.Wrap };
        _fallback.Margin = new Thickness(16, 0, 0, 0);
        _fallback.VerticalAlignment = VerticalAlignment.Center;
        _fallback.Click += (_, _) => Change(s => s.FallbackToAnyFormat = _fallback.IsChecked == true);
        formatRow.Children.Add(_fallback);
        head.Children.Add(formatRow);
        head.Children.Add(Wrap("Formats are what the free source offers for that song; nothing is converted.", "Muted", new Thickness(0, 4, 0, 0)));

        var folderRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        folderRow.Children.Add(Label("Save to"));
        _folder.IsReadOnly = true;
        _folder.MinWidth = 320;
        _folder.VerticalContentAlignment = VerticalAlignment.Center;
        folderRow.Children.Add(_folder);
        folderRow.Children.Add(Btn("Change...", ChooseFolder));
        folderRow.Children.Add(Btn("Open folder", () => OpenFolder(_service.Store.Settings.ResolvedFolder())));
        folderRow.Children.Add(Btn("Test connection", () => new DiagnosticsWindow { Owner = Window.GetWindow(this) }.ShowDialog()));
        head.Children.Add(folderRow);
        SetRow(head, 0);
        Children.Add(head);

        _empty = Wrap("No favourites yet. Press the heart on the Dynamic Island while a song plays.", "Muted", new Thickness(0, 16, 0, 0));
        var filterRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        filterRow.Children.Add(Label("Genre"));
        _genreFilter.MinWidth = 190;
        _genreFilter.SelectionChanged += (_, _) =>
        {
            if (_loading || _genreFilter.SelectedItem is not string choice) return;
            _genreChoice = _genreFilter.SelectedIndex == 0 ? "" : choice;
            Refresh();
        };
        filterRow.Children.Add(_genreFilter);
        var body = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        body.Children.Add(filterRow);
        body.Children.Add(_empty);
        body.Children.Add(_list);
        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _scroll.Content = body;
        _scroll.Focusable = false;

        // The tabs: All, then one per mood. The list lives inside whichever tab is selected, so every tab shows its own songs.
        _tabs.Items.Add(new TabItem { Tag = "", Header = "All" });
        foreach ((string key, string label) in FavouriteMoods.All) _tabs.Items.Add(new TabItem { Tag = key, Header = label });
        ((TabItem)_tabs.Items[0]!).Content = _scroll;
        _tabs.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, _tabs)) return;
            foreach (TabItem t in _tabs.Items) t.Content = null;
            if (_tabs.SelectedItem is not TabItem now) return;
            now.Content = _scroll;
            _moodFilter = (string)now.Tag;
            if (!_loading) Refresh();
        };
        SetRow(_tabs, 1);
        Children.Add(_tabs);

        // The store lives for the whole app; this view only listens while it is loaded, so a closed settings window is not kept alive by it. A change
        // that arrives while the view is hidden (window in the tray, another tab) is drawn once when it is shown again, not while nobody can see it.
        Loaded += (_, _) =>
        {
            _service.Store.Changed += OnStoreChanged;
            if (_stale) RefreshNow();
        };
        Unloaded += (_, _) =>
        {
            _service.Store.Changed -= OnStoreChanged;
            _stale = true; // changes made meanwhile are not heard
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _stale) RefreshNow();
        };
        Refresh();
    }

    private void Change(Action<FavouriteSettings> apply)
    {
        if (_loading) return;
        apply(_service.Store.Settings);
        _service.Store.SaveSettings();
    }

    private void ChooseFolder()
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Where should free copies of your favourites be saved?", SelectedPath = _service.Store.Settings.ResolvedFolder() };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        Change(s => s.Folder = dialog.SelectedPath);
    }

    private bool _stale;

    private void OnStoreChanged() => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (IsVisible) RefreshNow();
        else _stale = true;
    }));

    private void RefreshNow()
    {
        _stale = false;
        Refresh();
    }

    internal void Refresh()
    {
        _loading = true;
        FavouriteSettings s = _service.Store.Settings;
        _auto.IsChecked = s.AutoDownload;
        _fallback.IsChecked = s.FallbackToAnyFormat;
        _format.SelectedIndex = Math.Max(0, Array.IndexOf(FavouriteSettings.Formats, s.Format));
        _folder.Text = s.ResolvedFolder();

        IReadOnlyList<FavouriteEntry> all = _service.Store.Items;

        // Tab headers show how many songs each mood holds.
        foreach (TabItem t in _tabs.Items)
        {
            string key = (string)t.Tag;
            int n = key.Length == 0 ? all.Count : all.Count(x => FavouriteMoods.Normalize(x.Mood) == key);
            string label = key.Length == 0 ? "All" : FavouriteMoods.Label(key);
            t.Header = n > 0 ? $"{label} ({n})" : label;
        }

        // The genre list holds the genres that exist in the favourites.
        string[] genres = all.Select(x => x.Genre).Where(g => g.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToArray();
        if (_genreChoice.Length > 0 && !genres.Contains(_genreChoice, StringComparer.OrdinalIgnoreCase)) _genreChoice = "";
        _genreFilter.Items.Clear();
        _genreFilter.Items.Add("All genres");
        foreach (string g in genres) _genreFilter.Items.Add(g);
        _genreFilter.SelectedIndex = _genreChoice.Length == 0 ? 0 : Array.FindIndex(genres, g => string.Equals(g, _genreChoice, StringComparison.OrdinalIgnoreCase)) + 1;

        _list.Children.Clear();
        IEnumerable<FavouriteEntry> shown = all;
        if (_moodFilter.Length > 0) shown = shown.Where(x => FavouriteMoods.Normalize(x.Mood) == _moodFilter);
        if (_genreChoice.Length > 0) shown = shown.Where(x => string.Equals(x.Genre, _genreChoice, StringComparison.OrdinalIgnoreCase));
        List<FavouriteEntry> items = shown.ToList();
        _loading = false;
        _empty.Text = all.Count == 0 ? "No favourites yet. Press the heart on the Dynamic Island while a song plays."
            : items.Count == 0 ? "No songs here yet. Songs are sorted by mood and genre when you press the heart; you can change a song's mood and genre on its card."
            : "";
        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (FavouriteEntry e in items) _list.Children.Add(Card(e));
    }

    /// <summary>The mood and genre of a song, as picked automatically; changing either one keeps the user's choice for good.</summary>
    private UIElement SortRow(FavouriteEntry e)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var mood = new ComboBox { MinWidth = 130, Margin = new Thickness(0, 0, 14, 4), ToolTip = "Which tab this song belongs to" };
        foreach ((string _, string label) in FavouriteMoods.All) mood.Items.Add(label);
        mood.SelectedIndex = Math.Max(0, Array.FindIndex(FavouriteMoods.All, m => m.Key == FavouriteMoods.Normalize(e.Mood)));
        mood.SelectionChanged += (_, _) =>
        {
            if (!_loading && mood.SelectedIndex >= 0) _service.SetMood(e.Id, FavouriteMoods.All[mood.SelectedIndex].Key);
        };
        var genre = new ComboBox { MinWidth = 150, Margin = new Thickness(0, 0, 14, 4), ToolTip = "The genre of this song" };
        genre.Items.Add("No genre");
        foreach (string g in SongClassifier.Genres) genre.Items.Add(g);
        if (e.Genre.Length > 0 && !genre.Items.Cast<string>().Contains(e.Genre, StringComparer.OrdinalIgnoreCase)) genre.Items.Add(e.Genre);
        genre.SelectedIndex = e.Genre.Length == 0 ? 0 : genre.Items.Cast<string>().ToList().FindIndex(g => string.Equals(g, e.Genre, StringComparison.OrdinalIgnoreCase));
        genre.SelectionChanged += (_, _) =>
        {
            if (!_loading && genre.SelectedIndex >= 0) _service.SetGenre(e.Id, genre.SelectedIndex == 0 ? "" : (string)genre.SelectedItem);
        };
        row.Children.Add(Label("Mood"));
        row.Children.Add(mood);
        row.Children.Add(Label("Genre"));
        row.Children.Add(genre);
        row.Children.Add(Wrap(e.SortedBy == "you" ? "chosen by you" : e.SortedBy == "auto" ? "sorted automatically (a guess)" : "", "Muted", new Thickness(0, 4, 0, 0)));
        return row;
    }

    internal int RowCount => _list.Children.Count;

    internal IReadOnlyList<string> TabHeaders => _tabs.Items.Cast<TabItem>().Select(t => (string)t.Header).ToList();

    /// <summary>For tests: switches to a mood tab ("" = All).</summary>
    internal void SelectMood(string key)
    {
        _tabs.SelectedItem = _tabs.Items.Cast<TabItem>().First(t => (string)t.Tag == key);
        UpdateLayout();
    }

    /// <summary>For tests: filters by a genre ("" = all genres).</summary>
    internal void SelectGenre(string genre)
    {
        _genreChoice = genre;
        Refresh();
    }

    private UIElement Card(FavouriteEntry e)
    {
        var stack = new StackPanel();
        stack.Children.Add(Text(e.DisplayName, 14, FontWeights.SemiBold, "Text", wrap: true));
        string details = string.Join("  ·  ", new[] { e.Album, e.Source, "saved " + e.SavedUtc.ToLocalTime().ToString("d MMM yyyy") }.Where(x => x.Length > 0));
        stack.Children.Add(Wrap(details, "Muted", new Thickness(0, 2, 0, 0)));
        stack.Children.Add(SortRow(e));
        stack.Children.Add(Wrap(StatusText(e), "Text", new Thickness(0, 6, 0, 0)));
        if (e.Status == FavouriteStatus.Downloaded && e.LicenseName.Length > 0)
        {
            stack.Children.Add(Wrap($"{e.Format.ToUpperInvariant()} · {e.LicenseName}" + (e.Author.Length > 0 ? " · " + e.Author : ""), "Muted", new Thickness(0, 2, 0, 0)));
        }

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (e.Status is FavouriteStatus.Saved or FavouriteStatus.NoFreeCopy or FavouriteStatus.Error)
        {
            buttons.Children.Add(Btn(e.Status == FavouriteStatus.Error ? "Try again" : "Find a free copy", () => _service.Retry(e.Id)));
        }

        if (e.Status != FavouriteStatus.Downloaded)
        {
            buttons.Children.Add(Btn("I have this file...", () => AttachOwnFile(e)));
        }

        if (e.Status == FavouriteStatus.Downloaded && File.Exists(e.FilePath))
        {
            buttons.Children.Add(Btn("Open", () => Open(e.FilePath)));
            buttons.Children.Add(Btn("Show in folder", () => ShowInFolder(e.FilePath)));
        }

        if (e.SourceUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) buttons.Children.Add(Btn("Source page", () => Open(e.SourceUrl)));
        buttons.Children.Add(Btn("Remove from favourites", () => _service.Store.Remove(e.Id)));
        stack.Children.Add(buttons);

        var card = new Border { Child = stack, Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 10), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        return card;
    }

    internal static string StatusText(FavouriteEntry e) => e.Status switch
    {
        FavouriteStatus.Saved => e.Note.Length > 0 ? "Saved. " + e.Note : "Saved. No download started.",
        FavouriteStatus.Searching => "Looking for a free copy...",
        FavouriteStatus.Downloading => e.Note.Length > 0 ? e.Note : "Downloading...",
        FavouriteStatus.Downloaded => "Downloaded: " + Path.GetFileName(e.FilePath) + (e.Note.Length > 0 ? ". " + e.Note : ""),
        FavouriteStatus.NoFreeCopy => e.Note,
        _ => e.Note,
    };

    private void AttachOwnFile(FavouriteEntry e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Pick the music file you already have for " + e.DisplayName, Filter = "Audio and video|*.mp3;*.flac;*.wav;*.ogg;*.opus;*.m4a;*.aac;*.mp4;*.webm|All files|*.*" };
        if (dialog.ShowDialog() != true) return;
        try { _service.AttachFile(e.Id, dialog.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Error("Could not add your file", ex); }
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { AppLog.Error("Could not open " + target, ex); }
    }

    private static void ShowInFolder(string file)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + file + "\"") { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { AppLog.Error("Could not show " + file, ex); }
    }

    private static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException) { AppLog.Error("Could not open " + folder, ex); }
    }

    private static TextBlock Text(string text, double size, FontWeight weight, string brushKey, bool wrap = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return t;
    }

    private static TextBlock Wrap(string text, string brushKey, Thickness margin)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin };
        t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return t;
    }

    private static TextBlock Label(string text)
    {
        var t = new TextBlock { Text = text, Width = 70, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    private static Button Btn(string text, Action click)
    {
        var b = new Button { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 4) };
        b.Click += (_, _) => click();
        return b;
    }
}
