using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Drift.Library;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Drift;

/// <summary>
/// A larger player to watch a clip before (or after) downloading it, with play/pause and a scrub bar (the browser's own controls).
/// It plays the downloaded file when there is one, otherwise the small stream the source itself offers
/// (never the full original, so previewing does not download the video). It never claims a preview that is not real:
/// if the stream cannot be played the window says so and offers the source page.
/// </summary>
internal sealed class PreviewWindow : Window
{
    private readonly LibraryItemViewModel _item;
    private readonly string? _localPath;
    private readonly Func<LibraryItemViewModel, Task> _download;
    private readonly WebView2 _web = new() { DefaultBackgroundColor = System.Drawing.Color.Black };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock _state = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
    private Button _retry = null!;
    private StackPanel _top = null!;
    private StackPanel _bottom = null!;
    private string? _html;
    private WindowStyle _savedStyle;
    private WindowState _savedState;

    public PreviewWindow(LibraryItemViewModel item, string? localPath, Func<LibraryItemViewModel, Task> download)
    {
        AccessibleNames.Watch(this); // names for screen readers, also for controls added later
        _item = item;
        _localPath = localPath is not null && File.Exists(localPath) ? localPath : null;
        _download = download;

        Title = "Preview - " + item.Title;
        Width = 1000;
        Height = 700;
        MinWidth = 640;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeManager.Attach(this);
        SetResourceReference(BackgroundProperty, "WindowBg");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        var title = new TextBlock { Text = item.Title, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
        _info.Text = item.Category + "  -  " + item.DetailsText + (item.LicenseShort.Length > 0 ? "  -  " + item.LicenseShort : "") + "\n" + (item.Id.StartsWith("file:", StringComparison.Ordinal) ? "Your own file: played from where it is on your PC and never uploaded." : item.StatusText)
                     + (string.IsNullOrWhiteSpace(item.Description) ? "" : "\n" + item.Description);
        _info.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _state.Text = _localPath is not null
            ? "Playing the downloaded file from your PC."
            : "Loading the preview stream from the source: " + item.PreviewNote;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (item.CanDownload && item.HasVerifiedSource)
        {
            Button downloadButton = Make(item.DownloadButtonText + (item.SizeText.Length > 0 ? " (" + item.SizeText + ")" : ""), true);
            downloadButton.Click += async (_, _) =>
            {
                Close();
                await _download(_item);
            };
            buttons.Children.Add(downloadButton);
        }

        if (item.CanDownload && item.HasVerifiedSource)
        {
            Button skip = Make("Skip / Don't download", false);
            skip.Click += (_, _) => Close();
            buttons.Children.Add(skip);
        }

        if (item.HasPageUrl)
        {
            Button page = Make("Source page", false);
            page.Click += (_, _) => OpenPage();
            buttons.Children.Add(page);
        }

        _retry = Make("Retry", false);
        _retry.Visibility = Visibility.Collapsed;
        _retry.Click += async (_, _) => await RetryAsync();
        buttons.Children.Insert(0, _retry);

        Button close = Make("Close preview", false);
        close.Click += (_, _) => Close();
        buttons.Children.Add(close);

        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(title);
        top.Children.Add(_info);
        var bottom = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        bottom.Children.Add(_state);
        bottom.Children.Add(buttons);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        _top = top;
        _bottom = bottom;
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(_web);
        Content = root;

        Loaded += async (_, _) => await StartAsync();
        Closed += (_, _) => _web.Dispose();
    }

    private static Button Make(string text, bool primary)
    {
        var button = new Button { Content = text, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(8, 0, 0, 0) };
        if (primary)
        {
            button.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        }

        return button;
    }

    private async Task StartAsync()
    {
        string? src;
        string? host = null;
        string? folder = null;
        if (_localPath is not null)
        {
            folder = Path.GetDirectoryName(_localPath);
            host = "preview.example";
            src = "https://" + host + "/" + Uri.EscapeDataString(Path.GetFileName(_localPath));
        }
        else if (_item.HasPreviewStream)
        {
            src = _item.PreviewUrl;
        }
        else
        {
            _state.Text = "The source offers no preview stream for this video. Use the source page to watch it there.";
            return;
        }

        try
        {
            var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required" };
            string dataFolder = Path.Combine(SettingsStore.FolderPath, "webview2-preview");
            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, dataFolder, options);
            await _web.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex)
        {
            AppLog.Error("The preview could not start WebView2", ex);
            _state.Text = "The preview player could not start (" + ex.Message + "). The WebView2 Runtime from Microsoft is needed.";
            _retry.Visibility = Visibility.Visible;
            return;
        }

        CoreWebView2 core = _web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.WebMessageReceived += (_, e) => OnMessage(e);
        core.ContainsFullScreenElementChanged += (_, _) => SetFullScreen(core.ContainsFullScreenElement);
        if (host is not null && folder is not null)
        {
            core.SetVirtualHostNameToFolderMapping(host, folder, CoreWebView2HostResourceAccessKind.Allow);
        }

        AppLog.Info($"Preview of '{_item.Title}': {(_localPath is not null ? "downloaded file" : "source stream " + _item.PreviewUrl)}");
        _html = PreviewHtml.Page(src);
        core.NavigateToString(_html);
    }

    /// <summary>The player's own full-screen button makes this window cover the screen too (and leaves it again).</summary>
    private void SetFullScreen(bool on)
    {
        if (on)
        {
            _savedStyle = WindowStyle;
            _savedState = WindowState;
            _top.Visibility = _bottom.Visibility = Visibility.Collapsed;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
        }
        else
        {
            _top.Visibility = _bottom.Visibility = Visibility.Visible;
            WindowStyle = _savedStyle;
            WindowState = _savedState;
        }
    }

    private async Task RetryAsync()
    {
        _retry.Visibility = Visibility.Collapsed;
        _state.Text = "Trying again...";
        if (_web.CoreWebView2 is not null && _html is not null)
        {
            _web.CoreWebView2.NavigateToString(_html);
        }
        else
        {
            await StartAsync();
        }
    }

    private void OnMessage(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(e.TryGetWebMessageAsString());
            string kind = doc.RootElement.GetProperty("t").GetString() ?? "";
            if (kind == "meta")
            {
                int w = doc.RootElement.GetProperty("w").GetInt32();
                int h = doc.RootElement.GetProperty("h").GetInt32();
                double d = doc.RootElement.GetProperty("d").GetDouble();
                _state.Text = (_localPath is not null ? "Playing your downloaded file" : "Playing the source's preview stream") +
                              $": {w}x{h}, {LibraryItemViewModel.FormatDuration(d)}." +
                              (_localPath is null ? " " + _item.PreviewNote + "." : "");
            }
            else if (kind == "error")
            {
                string text = doc.RootElement.GetProperty("text").GetString() ?? "unknown error";
                AppLog.Error("Preview failed: " + text);
                _state.Text = "The preview could not be played: " + text + (_item.HasPageUrl ? " You can still watch it on the source page." : "");
                _retry.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            AppLog.Error("Unreadable message from the preview page", ex);
        }
    }

    private void OpenPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = _item.PageUrl, UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Error("Could not open the source page", ex);
        }
    }
}
