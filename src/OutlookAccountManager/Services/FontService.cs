using System;
using System.Windows;
using System.Windows.Media;

namespace OutlookAccountManager.Services;

// Fonts (v0.18 Item 8 — Shoaib, 2026-11-29).
//
// The base TextBlock/Button/TextBox/ComboBox styles in App.xaml bind
// FontFamily/FontSize to the AppFontFamily/AppFontSize resources with
// DynamicResource (the same live mechanism the i18n strings use), and
// the three Window roots do the same. Replacing those two resource
// values here re-resolves every binding the moment the user picks a
// font — no restart. Elements with an explicit FontSize (titles 22,
// card titles 16, labels 13, status text 12.5...) keep their designed
// sizes by design: the size option moves the BASE size only
// (Compact 12.0 / Default 13.0 -> Large 15; v0.31 clean mockup base
// 13px; v0.32 adds Compact from the HTML mockup's font-size list;
// v0.42 renames "Normal" to "Default", the HTML mockup's label —
// NormalizeSize maps the old saved "Normal" to "Default").
public static class FontService
{
    public static readonly string[] Families = { "Segoe UI", "Calibri", "Verdana" };

    public static string NormalizeFamily(string? saved)
    {
        if (string.IsNullOrWhiteSpace(saved)) return "Segoe UI";
        foreach (var f in Families)
            if (f.Equals(saved.Trim(), StringComparison.OrdinalIgnoreCase)) return f;
        return "Segoe UI";
    }

    public static string NormalizeSize(string? saved)
        => string.Equals(saved?.Trim(), "Large", StringComparison.OrdinalIgnoreCase) ? "Large"
        : string.Equals(saved?.Trim(), "Compact", StringComparison.OrdinalIgnoreCase) ? "Compact" : "Default";

    public static double SizeFor(string? sizeMode)
        => NormalizeSize(sizeMode) switch { "Large" => 15.0, "Compact" => 12.0, _ => 13.0 };

    // Safe to call before any window exists (Application.Current may be
    // null in unit tests — then it does nothing).
    public static void Apply(string? family, string? sizeMode)
    {
        var app = Application.Current;
        if (app == null) return;
        app.Resources["AppFontFamily"] = new FontFamily(NormalizeFamily(family));
        app.Resources["AppFontSize"] = SizeFor(sizeMode);
    }
}
