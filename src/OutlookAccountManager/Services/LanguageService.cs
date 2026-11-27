using System;
using System.Linq;
using System.Windows;

namespace OutlookAccountManager.Services;

// Multi-language support (v0.04): English (default), Roman Urdu, Bengali, Spanish.
// Strings live in Strings/Strings.{en,ur,bn,es}.xaml. XAML uses {DynamicResource Key};
// code uses L.T("Key") — which never returns blank: a missing key returns the
// key itself, and App.xaml merges Strings.en.xaml by default, so at minimum
// the English text is always available. Urdu is ROMAN Urdu (Latin script) only.
public static class L
{
    public static string T(string key, params object[] args)
    {
        string? value = null;
        try { value = Application.Current?.Resources[key] as string; } catch { }
        if (string.IsNullOrEmpty(value)) value = key;
        if (args == null || args.Length == 0) return value;
        try { return string.Format(value, args); } catch { return value; }
    }
}

public static class LanguageService
{
    public static string CurrentCode { get; private set; } = "en";

    public static string CodeForDisplay(string? display) => display switch
    {
        "Roman Urdu" => "ur",
        "Bengali" => "bn",
        "Spanish" => "es",
        _ => "en",
    };

    public static string DisplayForCode(string? code) => code switch
    {
        "ur" => "Roman Urdu",
        "bn" => "Bengali",
        "es" => "Spanish",
        _ => "English",
    };

    // Swaps the merged language dictionary at runtime (live reload — DynamicResource
    // bindings pick the new strings up immediately, no restart needed).
    public static void Apply(string? code)
    {
        code = string.IsNullOrWhiteSpace(code) ? "en" : code.Trim().ToLowerInvariant();
        if (code is not ("en" or "ur" or "bn" or "es")) code = "en";
        var app = Application.Current;
        if (app == null) { CurrentCode = code; return; }
        try
        {
            var dict = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/Strings/Strings.{code}.xaml", UriKind.Absolute)
            };
            // Remove any previously applied language dictionary (including the
            // en one merged in App.xaml — it is re-added below when code is en).
            var old = app.Resources.MergedDictionaries
                .Where(d => d.Source != null && d.Source.OriginalString.Contains("Strings/Strings.", StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var d in old) app.Resources.MergedDictionaries.Remove(d);
            app.Resources.MergedDictionaries.Add(dict);
            CurrentCode = code;
        }
        catch
        {
            // Missing/broken dictionary (e.g. a translation not shipped yet) —
            // fall back to English instead of leaving the UI without strings.
            if (code != "en") Apply("en");
        }
    }
}
