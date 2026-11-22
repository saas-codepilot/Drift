using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MacAerialScreenSaver.Favourites;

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

    public FavouritesView(FavouriteService? service = null)
    {
        _service = service ?? FavouriteService.Shared;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Margin = new Thickness(20, 16, 20, 16);

        var head = new StackPanel();
        head.Children.Add(Text("Favourites", 20, FontWeights.SemiBold, "Text"));
        head.Children.Add(Wrap("Press the heart on the Dynamic Island while a song plays. The title and details are saved here, and AeroScape looks for a free copy to download. " +
            "Only freely licensed files (public domain, CC0, CC BY, CC BY-SA) from Wikimedia Commons are ever downloaded, each with a details file crediting the author. " +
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
        head.Children.Add(folderRow);
        SetRow(head, 0);
        Children.Add(head);

        _empty = Wrap("No favourites yet. Press the heart on the Dynamic Island while a song plays.", "Muted", new Thickness(0, 16, 0, 0));
        var body = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        body.Children.Add(_empty);
        body.Children.Add(_list);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body, Focusable = false };
        SetRow(scroll, 1);
        Children.Add(scroll);

        _service.Store.Changed += () => Dispatcher.BeginInvoke(new Action(Refresh));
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

    internal void Refresh()
    {
        _loading = true;
        FavouriteSettings s = _service.Store.Settings;
        _auto.IsChecked = s.AutoDownload;
        _fallback.IsChecked = s.FallbackToAnyFormat;
        _format.SelectedIndex = Math.Max(0, Array.IndexOf(FavouriteSettings.Formats, s.Format));
        _folder.Text = s.ResolvedFolder();
        _loading = false;

        _list.Children.Clear();
        IReadOnlyList<FavouriteEntry> items = _service.Store.Items;
        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (FavouriteEntry e in items) _list.Children.Add(Card(e));
    }

    internal int RowCount => _list.Children.Count;

    private UIElement Card(FavouriteEntry e)
    {
        var stack = new StackPanel();
        stack.Children.Add(Text(e.DisplayName, 14, FontWeights.SemiBold, "Text", wrap: true));
        string details = string.Join("  ·  ", new[] { e.Album, e.Source, "saved " + e.SavedUtc.ToLocalTime().ToString("d MMM yyyy") }.Where(x => x.Length > 0));
        stack.Children.Add(Wrap(details, "Muted", new Thickness(0, 2, 0, 0)));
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
