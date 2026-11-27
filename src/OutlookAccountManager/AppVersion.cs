namespace OutlookAccountManager;

// Single source of truth in code. VERSION file at the repo root is the
// authoritative version; scripts/check-version.ps1 fails the build when
// this constant, the .csproj <Version> or the installer disagree with it.
public static class AppVersion
{
    public const string Current = "1.0.0";
    public const string Display = "v1.0.0";
}
