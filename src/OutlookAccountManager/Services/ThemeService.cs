using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace OutlookAccountManager.Services;

// Appearance themes (v0.18 Item 8 — Shoaib, 2026-11-29).
//
// HOW IT WORKS — read this before touching it. Every colour in the app
// is a SolidColorBrush instance in Application.Resources (App.xaml).
// XAML references those brushes with {StaticResource XxxBrush}, which
// resolves to THE SAME brush object at parse time. So the theme does
// NOT swap dictionaries (that would leave already-parsed styles
// pointing at the old brushes) and does NOT need DynamicResource:
// it MUTATES the shared brush instances' Color. Every element using
// the brush re-renders live, the moment the user picks a theme —
// no restart, no re-parse. The two gradients (HeaderGradient,
// BannerGradient) are mutated the same way, stop by stop.
// The Color TOKENS in App.xaml (Bg, Panel, Amber...) are only the
// parse-time defaults — they keep the LightBlue values, so the
// default theme is byte-identical to 0.17. Palettes below must list
// EVERY brush the service touches; check-appearance.ps1 enforces
// that all four palettes have identical key sets and that LightBlue
// equals App.xaml exactly.
//
// FIXED colours (not in any palette, same in every theme — by design):
// YellowBrush #FFC83D (star/brand amber), the Accent nav colours
// #F5A623/#BFD3EC (v0.18 Item 9, Shoaib's pick), translucent white/
// black overlays, and semantic icon reds/greens that keep their
// meaning in every theme (their brush VALUES still differ per theme
// where contrast needs it — e.g. GreenLight is brighter on Dark).
public static class ThemeService
{
    public static readonly string[] Keys = { "LightBlue", "Dark", "Green", "Amber" };

    public static string DisplayName(string key) => key switch
    {
        "Dark" => "Dark",
        "Green" => "Green / Teal",
        "Amber" => "Amber / Warm",
        _ => "Light Blue",
    };

    // Old installs saved "Outlook Automation (Light)" (the only theme
    // 0.04-0.17 offered) or "Command Workspace" (the pre-0.04 dark
    // theme name); both map to LightBlue now.
    public static string NormalizeKey(string? saved)
    {
        if (string.IsNullOrWhiteSpace(saved)) return "LightBlue";
        var s = saved.Trim();
        if (s.Equals("Dark", StringComparison.OrdinalIgnoreCase)) return "Dark";
        if (s.Equals("Green", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Green / Teal", StringComparison.OrdinalIgnoreCase)) return "Green";
        if (s.Equals("Amber", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Amber / Warm", StringComparison.OrdinalIgnoreCase)) return "Amber";
        return "LightBlue";
    }

    public static string Current { get; private set; } = "LightBlue";

    // Palette: brush key (or "GradientName:index" for a gradient stop)
    // -> hex colour. LightBlue MUST equal App.xaml exactly.
    private static readonly Dictionary<string, Dictionary<string, string>> Palettes = new()
    {
        ["LightBlue"] = new()
        {
            ["BgBrush"] = "#EAF2FB", ["PanelBrush"] = "#FFFFFF", ["CardBrush"] = "#FFFFFF",
            ["BorderBrush"] = "#E1EAF6", ["InputBorderBrush"] = "#C9D8EC", ["LineBrush"] = "#D8E4F2",
            ["HoverBrush"] = "#EAF2FB",
            ["AmberBrush"] = "#0F6CBD", ["AmberHoverBrush"] = "#0B57D0", ["AmberPressedBrush"] = "#083B8A",
            ["AmberTintBrush"] = "#DBEAFE",
            ["TextBrush"] = "#17233B", ["MutedBrush"] = "#5B6B84", ["LabelTextBrush"] = "#33465E",
            ["CardTitleBrush"] = "#102A52",
            ["GreenBrush"] = "#1A9E4B", ["GreenLightBrush"] = "#16A34A",
            ["RedBrush"] = "#D13438", ["RedLightBrush"] = "#B91C1C",
            ["SidebarBrush"] = "#0B2A5B", ["SidebarDarkBrush"] = "#081F45",
            ["SidebarHoverBrush"] = "#1AFFFFFF", ["SidebarMutedBrush"] = "#B9C8E2",
            ["OrangeBrush"] = "#E67E00", ["OrangeTintBrush"] = "#FEF3C7",
            ["PurpleBrush"] = "#7C3AED", ["PurpleTintBrush"] = "#EDE9FE",
            ["BlueBrush"] = "#0F6CBD", ["TintBlueBrush"] = "#DBEAFE", ["TintGreenBrush"] = "#DCFCE7",
            ["TintOrangeBrush"] = "#FEF3C7", ["TintPurpleBrush"] = "#EDE9FE",
            ["NoteAmberBgBrush"] = "#FFF7E6", ["NoteAmberBorderBrush"] = "#F5D48B",
            ["NoteBlueBgBrush"] = "#EAF3FF", ["NoteBlueBorderBrush"] = "#B9D6F5",
            ["PillGreenBgBrush"] = "#E6F7EC", ["PillGreenFgBrush"] = "#137333",
            ["PillBlueBgBrush"] = "#E6F0FE", ["PillBlueFgBrush"] = "#0B57D0",
            ["PillOrangeBgBrush"] = "#FEF3E2", ["PillOrangeFgBrush"] = "#B45309",
            ["PillGreyBgBrush"] = "#EEF1F5", ["PillGreyFgBrush"] = "#5F6368",
            ["PillRedBgBrush"] = "#FDECEC", ["PillRedFgBrush"] = "#B3261E",
            ["PillPurpleBgBrush"] = "#F1EAFE", ["PillPurpleFgBrush"] = "#6D28D9",
            ["SubtleBgBrush"] = "#F8FAFC", ["TintBgBrush"] = "#F4F9FF", ["NoteTextBrush"] = "#123E6E",
            ["SidebarPanelBrush"] = "#123A75", ["SuccessDarkBrush"] = "#15803D",
            ["ReadyBgBrush"] = "#E7F8ED", ["ReadyBorderBrush"] = "#BDE8CB",
            ["WarningTextBrush"] = "#6B4E00", ["LightTextBrush"] = "#CFE3F8",
            ["TintPanelBrush"] = "#D8E7F8", ["TabChipBrush"] = "#EDF3FC",
            ["DangerBgBrush"] = "#FEF2F2", ["DangerBorderBrush"] = "#FCA5A5",
            ["DangerHoverBrush"] = "#FEE2E2", ["DangerPressedBrush"] = "#FECACA",
            ["GreenPressedBrush"] = "#166534", ["PurplePressedBrush"] = "#5B21B6",
            ["NavPressedBrush"] = "#1E4A7A", ["HeaderHoverBrush"] = "#2E86DE",
            ["HeaderPressedBrush"] = "#1E5AA8",
            ["HeaderGradient:0"] = "#083B8A", ["HeaderGradient:1"] = "#0F6CBD", ["HeaderGradient:2"] = "#2B8FE8",
            ["BannerGradient:0"] = "#0B2A5B", ["BannerGradient:1"] = "#0F6CBD",
        },
        ["Dark"] = new()
        {
            ["BgBrush"] = "#1B1F27", ["PanelBrush"] = "#232833", ["CardBrush"] = "#232833",
            ["BorderBrush"] = "#333B4A", ["InputBorderBrush"] = "#3A4356", ["LineBrush"] = "#333B4A",
            ["HoverBrush"] = "#2C3444",
            ["AmberBrush"] = "#0F6CBD", ["AmberHoverBrush"] = "#2B8FE8", ["AmberPressedBrush"] = "#0B57D0",
            ["AmberTintBrush"] = "#1B3A5C",
            ["TextBrush"] = "#E8EDF5", ["MutedBrush"] = "#9AA8C0", ["LabelTextBrush"] = "#C3CEDF",
            ["CardTitleBrush"] = "#FFFFFF",
            ["GreenBrush"] = "#2FBF62", ["GreenLightBrush"] = "#34C759",
            ["RedBrush"] = "#F87171", ["RedLightBrush"] = "#EF4444",
            ["SidebarBrush"] = "#141A26", ["SidebarDarkBrush"] = "#0E1320",
            ["SidebarHoverBrush"] = "#1AFFFFFF", ["SidebarMutedBrush"] = "#B9C8E2",
            ["OrangeBrush"] = "#F59E0B", ["OrangeTintBrush"] = "#3D2E12",
            ["PurpleBrush"] = "#A78BFA", ["PurpleTintBrush"] = "#2C2144",
            ["BlueBrush"] = "#0F6CBD", ["TintBlueBrush"] = "#1B3A5C", ["TintGreenBrush"] = "#173A26",
            ["TintOrangeBrush"] = "#3D2E12", ["TintPurpleBrush"] = "#2C2144",
            ["NoteAmberBgBrush"] = "#3D2E12", ["NoteAmberBorderBrush"] = "#8A6D1B",
            ["NoteBlueBgBrush"] = "#1B3A5C", ["NoteBlueBorderBrush"] = "#2E5A8A",
            ["PillGreenBgBrush"] = "#173A26", ["PillGreenFgBrush"] = "#4ADE80",
            ["PillBlueBgBrush"] = "#1B3A5C", ["PillBlueFgBrush"] = "#7FB8F5",
            ["PillOrangeBgBrush"] = "#3D2E12", ["PillOrangeFgBrush"] = "#F5B74B",
            ["PillGreyBgBrush"] = "#2C3444", ["PillGreyFgBrush"] = "#C3CEDF",
            ["PillRedBgBrush"] = "#3D1F22", ["PillRedFgBrush"] = "#F87171",
            ["PillPurpleBgBrush"] = "#2C2144", ["PillPurpleFgBrush"] = "#C4B5FD",
            ["SubtleBgBrush"] = "#1E242F", ["TintBgBrush"] = "#202634", ["NoteTextBrush"] = "#A9C6F5",
            ["SidebarPanelBrush"] = "#1E2C47", ["SuccessDarkBrush"] = "#4ADE80",
            ["ReadyBgBrush"] = "#173A26", ["ReadyBorderBrush"] = "#2A5C3A",
            ["WarningTextBrush"] = "#F5B74B", ["LightTextBrush"] = "#CFE3F8",
            ["TintPanelBrush"] = "#202634", ["TabChipBrush"] = "#202634",
            ["DangerBgBrush"] = "#3D1F22", ["DangerBorderBrush"] = "#7A2E2E",
            ["DangerHoverBrush"] = "#4A2427", ["DangerPressedBrush"] = "#5C2E33",
            ["GreenPressedBrush"] = "#14532D", ["PurplePressedBrush"] = "#4C1D95",
            ["NavPressedBrush"] = "#2C3A55", ["HeaderHoverBrush"] = "#2E6DA8",
            ["HeaderPressedBrush"] = "#1D4E7A",
            ["HeaderGradient:0"] = "#0E1320", ["HeaderGradient:1"] = "#16406E", ["HeaderGradient:2"] = "#1D5C96",
            ["BannerGradient:0"] = "#0E1320", ["BannerGradient:1"] = "#16406E",
        },
        ["Green"] = new()
        {
            ["BgBrush"] = "#EAF6F3", ["PanelBrush"] = "#FFFFFF", ["CardBrush"] = "#FFFFFF",
            ["BorderBrush"] = "#D5E8E2", ["InputBorderBrush"] = "#B8D8CF", ["LineBrush"] = "#D5E8E2",
            ["HoverBrush"] = "#E3F2ED",
            ["AmberBrush"] = "#0E7C6B", ["AmberHoverBrush"] = "#0B6B5C", ["AmberPressedBrush"] = "#095C4F",
            ["AmberTintBrush"] = "#D9F2EC",
            ["TextBrush"] = "#12291F", ["MutedBrush"] = "#5B7A6E", ["LabelTextBrush"] = "#2F4A3E",
            ["CardTitleBrush"] = "#0C2E22",
            ["GreenBrush"] = "#1A9E4B", ["GreenLightBrush"] = "#16A34A",
            ["RedBrush"] = "#D13438", ["RedLightBrush"] = "#B91C1C",
            ["SidebarBrush"] = "#0B3D33", ["SidebarDarkBrush"] = "#082E26",
            ["SidebarHoverBrush"] = "#1AFFFFFF", ["SidebarMutedBrush"] = "#B9D8CE",
            ["OrangeBrush"] = "#E67E00", ["OrangeTintBrush"] = "#FEF3C7",
            ["PurpleBrush"] = "#7C3AED", ["PurpleTintBrush"] = "#EDE9FE",
            ["BlueBrush"] = "#0E7C6B", ["TintBlueBrush"] = "#D9F2EC", ["TintGreenBrush"] = "#DCFCE7",
            ["TintOrangeBrush"] = "#FEF3C7", ["TintPurpleBrush"] = "#EDE9FE",
            ["NoteAmberBgBrush"] = "#FFF7E6", ["NoteAmberBorderBrush"] = "#F5D48B",
            ["NoteBlueBgBrush"] = "#E4F2EC", ["NoteBlueBorderBrush"] = "#A8D5C5",
            ["PillGreenBgBrush"] = "#E6F7EC", ["PillGreenFgBrush"] = "#137333",
            ["PillBlueBgBrush"] = "#D9F2EC", ["PillBlueFgBrush"] = "#0B6B5C",
            ["PillOrangeBgBrush"] = "#FEF3E2", ["PillOrangeFgBrush"] = "#B45309",
            ["PillGreyBgBrush"] = "#EEF1F5", ["PillGreyFgBrush"] = "#5F6368",
            ["PillRedBgBrush"] = "#FDECEC", ["PillRedFgBrush"] = "#B3261E",
            ["PillPurpleBgBrush"] = "#F1EAFE", ["PillPurpleFgBrush"] = "#6D28D9",
            ["SubtleBgBrush"] = "#F2F8F5", ["TintBgBrush"] = "#EFF7F3", ["NoteTextBrush"] = "#0F4C3A",
            ["SidebarPanelBrush"] = "#0F4C3A", ["SuccessDarkBrush"] = "#15803D",
            ["ReadyBgBrush"] = "#E7F8ED", ["ReadyBorderBrush"] = "#BDE8CB",
            ["WarningTextBrush"] = "#6B4E00", ["LightTextBrush"] = "#CFE3F8",
            ["TintPanelBrush"] = "#DCEFE7", ["TabChipBrush"] = "#E4F2EC",
            ["DangerBgBrush"] = "#FEF2F2", ["DangerBorderBrush"] = "#FCA5A5",
            ["DangerHoverBrush"] = "#FEE2E2", ["DangerPressedBrush"] = "#FECACA",
            ["GreenPressedBrush"] = "#14532D", ["PurplePressedBrush"] = "#4C1D95",
            ["NavPressedBrush"] = "#14594C", ["HeaderHoverBrush"] = "#14957F",
            ["HeaderPressedBrush"] = "#0B6B5C",
            ["HeaderGradient:0"] = "#095C4F", ["HeaderGradient:1"] = "#0E7C6B", ["HeaderGradient:2"] = "#14A085",
            ["BannerGradient:0"] = "#0B3D33", ["BannerGradient:1"] = "#0E7C6B",
        },
        ["Amber"] = new()
        {
            ["BgBrush"] = "#FBF3E7", ["PanelBrush"] = "#FFFFFF", ["CardBrush"] = "#FFFFFF",
            ["BorderBrush"] = "#EADFCB", ["InputBorderBrush"] = "#DCC9A8", ["LineBrush"] = "#EADFCB",
            ["HoverBrush"] = "#F7EEDD",
            ["AmberBrush"] = "#B45309", ["AmberHoverBrush"] = "#92400E", ["AmberPressedBrush"] = "#78350F",
            ["AmberTintBrush"] = "#FDEED3",
            ["TextBrush"] = "#2B2118", ["MutedBrush"] = "#7A6A58", ["LabelTextBrush"] = "#4A3D2E",
            ["CardTitleBrush"] = "#2E1F0E",
            ["GreenBrush"] = "#1A9E4B", ["GreenLightBrush"] = "#16A34A",
            ["RedBrush"] = "#D13438", ["RedLightBrush"] = "#B91C1C",
            ["SidebarBrush"] = "#3D2A12", ["SidebarDarkBrush"] = "#2E1F0C",
            ["SidebarHoverBrush"] = "#1AFFFFFF", ["SidebarMutedBrush"] = "#D8C9B0",
            ["OrangeBrush"] = "#D97706", ["OrangeTintBrush"] = "#FEF3C7",
            ["PurpleBrush"] = "#7C3AED", ["PurpleTintBrush"] = "#EDE9FE",
            ["BlueBrush"] = "#B45309", ["TintBlueBrush"] = "#FDEED3", ["TintGreenBrush"] = "#DCFCE7",
            ["TintOrangeBrush"] = "#FEF3C7", ["TintPurpleBrush"] = "#EDE9FE",
            ["NoteAmberBgBrush"] = "#FFF7E6", ["NoteAmberBorderBrush"] = "#F5D48B",
            ["NoteBlueBgBrush"] = "#FDEED3", ["NoteBlueBorderBrush"] = "#E8C88A",
            ["PillGreenBgBrush"] = "#E6F7EC", ["PillGreenFgBrush"] = "#137333",
            ["PillBlueBgBrush"] = "#FDEED3", ["PillBlueFgBrush"] = "#92400E",
            ["PillOrangeBgBrush"] = "#FEF3E2", ["PillOrangeFgBrush"] = "#B45309",
            ["PillGreyBgBrush"] = "#EEF1F5", ["PillGreyFgBrush"] = "#5F6368",
            ["PillRedBgBrush"] = "#FDECEC", ["PillRedFgBrush"] = "#B3261E",
            ["PillPurpleBgBrush"] = "#F1EAFE", ["PillPurpleFgBrush"] = "#6D28D9",
            ["SubtleBgBrush"] = "#FAF6EE", ["TintBgBrush"] = "#FDF8EF", ["NoteTextBrush"] = "#5C3A0E",
            ["SidebarPanelBrush"] = "#5C3A0E", ["SuccessDarkBrush"] = "#15803D",
            ["ReadyBgBrush"] = "#E7F8ED", ["ReadyBorderBrush"] = "#BDE8CB",
            ["WarningTextBrush"] = "#6B4E00", ["LightTextBrush"] = "#F5E6C8",
            ["TintPanelBrush"] = "#F3E8D2", ["TabChipBrush"] = "#F7EEDD",
            ["DangerBgBrush"] = "#FEF2F2", ["DangerBorderBrush"] = "#FCA5A5",
            ["DangerHoverBrush"] = "#FEE2E2", ["DangerPressedBrush"] = "#FECACA",
            ["GreenPressedBrush"] = "#14532D", ["PurplePressedBrush"] = "#4C1D95",
            ["NavPressedBrush"] = "#5C3A0E", ["HeaderHoverBrush"] = "#C97A1F",
            ["HeaderPressedBrush"] = "#92400E",
            ["HeaderGradient:0"] = "#78350F", ["HeaderGradient:1"] = "#B45309", ["HeaderGradient:2"] = "#D97706",
            ["BannerGradient:0"] = "#3D2A12", ["BannerGradient:1"] = "#B45309",
        },
    };

    public static IReadOnlyDictionary<string, string> Palette(string key)
        => Palettes.TryGetValue(NormalizeKey(key), out var p) ? p : Palettes["LightBlue"];

    // Live brush lookup for code-behind (same pattern as PillBrushes):
    // returns the SHARED Application.Resources brush, so a button or
    // tab chip coloured in code follows theme changes exactly like
    // XAML does. Falls back to a fresh brush in the LightBlue colour
    // when the app resources are unavailable (unit tests).
    public static SolidColorBrush Brush(string key, string fallbackHex)
    {
        try
        {
            if (Application.Current?.TryFindResource(key) is SolidColorBrush found)
                return found;
        }
        catch { }
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallbackHex));
    }

    // Applies the theme LIVE by mutating the shared brush instances.
    // Unknown keys fall back to LightBlue (see NormalizeKey). Safe to
    // call before any window exists (Application.Current may be null
    // in unit tests — then it only records Current).
    public static void Apply(string? key)
    {
        var norm = NormalizeKey(key);
        Current = norm;
        var app = Application.Current;
        if (app == null) return;
        var palette = Palettes[norm];
        foreach (var kv in palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(kv.Value);
            if (kv.Key.Contains(':'))
            {
                // Gradient stop: "HeaderGradient:1".
                var parts = kv.Key.Split(':');
                if (app.TryFindResource(parts[0]) is LinearGradientBrush g
                    && int.TryParse(parts[1], out var idx) && idx < g.GradientStops.Count)
                    g.GradientStops[idx].Color = color;
            }
            else if (app.TryFindResource(kv.Key) is SolidColorBrush b)
            {
                b.Color = color;
            }
        }
    }
}
