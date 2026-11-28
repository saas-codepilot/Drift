using System.Runtime.CompilerServices;

namespace Drift.Tests;

internal static class TestAssemblySetup
{
    /// <summary>
    /// Registers Drift's screen-reader naming before any test creates a control, exactly as App.OnStartup does before the first window. WPF caches each
    /// control type's class handlers when the type is first used, so registering later (from inside one test) misses types other tests already used.
    /// </summary>
    [ModuleInitializer]
    internal static void RegisterLikeTheApp()
    {
        try
        {
            AccessibleNames.Register();
        }
        catch (Exception)
        {
            // Not on Windows (WPF missing): the tests that need it cannot run here anyway.
        }
    }
}
