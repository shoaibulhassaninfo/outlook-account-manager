namespace OutlookAccountManager.Services
{
    /// <summary>
    /// Test-only localizer stub: returns the key itself, exactly like the
    /// real L.T when no WPF Application exists (see LanguageService.cs).
    /// The real LanguageService is NOT linked — it needs WPF.
    /// </summary>
    public static class L
    {
        public static string T(string key, params object[] args)
        {
            if (args == null || args.Length == 0) return key;
            try { return string.Format(key, args); } catch { return key; }
        }
    }
}

namespace System.Windows
{
    /// <summary>
    /// Test-only stub for System.Windows.Application (lives in
    /// PresentationFramework, Windows-only). The updater tests never call
    /// LaunchInstallerAndExit on Linux; this exists only so the REAL
    /// UpdateService.cs compiles in this net8.0 test app.
    /// </summary>
    public sealed class Application
    {
        public static Application Current => null!;
        public void Shutdown() { }
    }
}
