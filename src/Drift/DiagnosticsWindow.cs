using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Drift.Library;

namespace Drift;

/// <summary>Runs the connection test and shows every measured step. The report is also saved so it can be sent for support.</summary>
internal sealed class DiagnosticsWindow : Window
{
    private readonly TextBox _box;
    private readonly Button _copy;
    private readonly TextBlock _status;
    private readonly CancellationTokenSource _cts = new();
    private string _report = "";

    public static string ReportPath => Path.Combine(SettingsStore.FolderPath, "diagnostics.txt");

    public DiagnosticsWindow()
    {
        AccessibleNames.Watch(this); // names for screen readers, also for controls added later
        Title = "Connection test";
        ThemeManager.Attach(this);
        SetResourceReference(BackgroundProperty, "WindowBg");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Width = 900;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _box = new TextBox
        {
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 0, 0, 8),
        };

        _status = new TextBlock { Text = "Testing...", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        _copy = new Button { Content = "Copy report", Padding = new Thickness(16, 0, 16, 0), IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Left };
        _copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(_report);
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not copy the report", ex);
            }
        };

        var panel = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(_status, Dock.Top);
        DockPanel.SetDock(_copy, Dock.Bottom);
        panel.Children.Add(_status);
        panel.Children.Add(_copy);
        panel.Children.Add(_box);
        Content = panel;

        Loaded += async (_, _) => await RunAsync();
        Closing += (_, _) => _cts.Cancel();
    }

    private async Task RunAsync()
    {
        try
        {
            Catalog catalog = CatalogLoader.Load();
            string sample = catalog.Items.FirstOrDefault(i => i.SourceId == "commons")?.SourceKey ?? "File:Night view of Chicago.webm";
            DiagnosticsResult result = await NetworkDiagnostics.RunAsync(sample, line => Dispatcher.Invoke(() =>
            {
                _box.AppendText(line + Environment.NewLine);
                _box.ScrollToEnd();
            }), _cts.Token);

            _report = result.Report;
            _status.Text = result.Verdict;
            _status.SetResourceReference(TextBlock.ForegroundProperty, result.InternetOk && result.ApiOk && result.FileOk ? "Ok" : "Danger");
            _copy.IsEnabled = true;
            try
            {
                Directory.CreateDirectory(SettingsStore.FolderPath);
                File.WriteAllText(ReportPath, _report);
                AppLog.Info("Connection test finished: " + result.Verdict + " Report: " + ReportPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Error("Could not save the connection report", ex);
            }
        }
        catch (OperationCanceledException)
        {
            // The window was closed.
        }
        catch (Exception ex)
        {
            AppLog.Error("The connection test itself failed", ex);
            _status.Text = "The connection test could not run: " + ex.Message;
            _status.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        }
    }
}
