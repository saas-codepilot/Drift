using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Drift;

/// <summary>Switches the whole application between the Dark and Light colour dictionaries at run time.</summary>
internal static class ThemeManager
{
    public const string Dark = "Dark";
    public const string Light = "Light";

    public static string Current { get; private set; } = Dark;

    /// <summary>Anything other than "Light" (including null or junk) means Dark, the default.</summary>
    public static string Normalize(string? name) => string.Equals(name?.Trim(), Light, StringComparison.OrdinalIgnoreCase) ? Light : Dark;

    /// <summary>Loads the theme dictionary into the application resources. Every DynamicResource updates immediately.</summary>
    public static void Apply(string? name, Appearance.AppearanceService? appearance = null)
    {
        Appearance.AppearanceService service = appearance ?? Appearance.AppearanceService.Shared;
        // A custom theme sits on the Dark or Light dictionary that suits its background; otherwise the plain choice decides.
        Current = service.BaseFor() ?? Normalize(name);
        Application? app = Application.Current;
        if (app is null || !app.Dispatcher.CheckAccess())
        {
            return;
        }

        var merged = app.Resources.MergedDictionaries;
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            string source = merged[i].Source?.OriginalString ?? "";
            if (source.Contains("Themes/Dark.xaml", StringComparison.OrdinalIgnoreCase) || source.Contains("Themes/Light.xaml", StringComparison.OrdinalIgnoreCase))
            {
                merged.RemoveAt(i);
            }
        }

        merged.Insert(0, new ResourceDictionary { Source = new Uri($"pack://application:,,,/Drift;component/Themes/{Current}.xaml", UriKind.Absolute) });

        service.ApplyTo(app);

        foreach (Window window in app.Windows)
        {
            ApplyTitleBar(window);
        }
    }

    /// <summary>Makes a window's title bar follow the theme, now and when it is created.</summary>
    public static void Attach(Window window)
    {
        window.SourceInitialized += (_, _) => ApplyTitleBar(window);
    }

    private static void ApplyTitleBar(Window window)
    {
        try
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            int dark = Current == Dark ? 1 : 0;
            // 20 on current Windows 10/11; 19 on the first builds that supported it. Failure just leaves the system title bar.
            if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            AppLog.Error("Could not set the title bar theme", ex);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
