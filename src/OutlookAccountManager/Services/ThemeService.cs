using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace OutlookAccountManager.Services;

// Appearance themes (v0.18 Item 8 — Shoaib, 2026-11-29; rebuilt
// v0.25 — the 0.18 live-mutation design could never work).
//
// HOW IT WORKS — read this before touching it. Every colour in the
// app is a SolidColorBrush instance in Application.Resources
// (App.xaml). XAML references those brushes with {DynamicResource
// XxxBrush} — the SAME live mechanism FontService already uses for
// fonts — so replacing the dictionary entry re-resolves every
// reference the moment the user picks a theme: no restart, no
// re-parse. Apply() REPLACES each entry with a FRESH brush (and
// each gradient with a fresh LinearGradientBrush built from the
// palette stops + the old StartPoint/EndPoint/offsets). It NEVER
// mutates an existing brush: the 0.18 design mutated the shared
// instances' .Color, but WPF freezes those instances once the
// styles/templates that reference them are sealed/applied, so the
// first theme change after launch threw InvalidOperationException
// ("Cannot set a property ... because it is in a read-only state",
// #FFEAF2FB = BgBrush) on EVERY theme — the crash existed since
// 0.18 and was never proven live until his 0.24 test. A frozen
// Freezable can never be unfrozen; Clone() does not help either
// (existing references still point at the frozen original) —
// replace + DynamicResource is the only live mechanism that works.
// The Color TOKENS in App.xaml (Bg, Panel, Amber...) are only the
// parse-time defaults — they keep the Amber (v0.31 clean mockup)
// values, so the default theme is the mockup. Palettes below must list
// EVERY brush the service touches; check-appearance.ps1 enforces
// that all four palettes have identical key sets and that Amber
// equals App.xaml exactly. LightBlue is UNCHANGED — a user who picks
// Light Blue still gets the old 0.17 design.
//
// FIXED colours (not in any palette, same in every theme — by design):
// YellowBrush #FFC83D (star/brand amber), the Accent nav colours
// #F5A623/#BFD3EC (v0.18 Item 9, Shoaib's pick), translucent white/
// black overlays, and semantic icon reds/greens that keep their
// meaning in every theme (their brush VALUES still differ per theme
// where contrast needs it — e.g. GreenLight is brighter on Dark).
// Fixed brushes stay {StaticResource}: nothing ever replaces or
// mutates them, so freezing them is harmless.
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

    public static string Current { get; private set; } = "Amber";

    // Palette: brush key (or "GradientName:index" for a gradient stop)
    // -> hex colour. Amber MUST equal App.xaml exactly (v0.31 default).
    private static readonly Dictionary<string, Dictionary<string, string>> Palettes = new()
    {
        ["LightBlue"] = new()
        {
            ["BgBrush"] = "#EAF2FB", ["PanelBrush"] = "#FFFFFF", ["CardBrush"] = "#FFFFFF",
            ["BorderBrush"] = "#E1EAF6", ["InputBorderBrush"] = "#9FB9DB", ["LineBrush"] = "#D8E4F2",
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
            // v0.42: HTML button + not-detected-row colours —
            // per theme from the muted/border tones, so the
            // not-detected rows read faded in every theme
            // while the logo IMAGES stay brand-coloured.
            ["BtnLightHoverBrush"] = "#F4F8FD", ["MiniBtnBgBrush"] = "#FFFFFF",
            ["MiniBtnBorderHoverBrush"] = "#C9D8EC",
            ["PillOffBgBrush"] = "#E1EAF6", ["PillOffFgBrush"] = "#5B6B84",
            // v0.44: row hover (was hardcoded #FFFBF2 in DarkGridRow),
            // table Open buttons (were hardcoded HTML #FFF7E8/#F3D9AE/
            // #D97A16/#FDF0D5 — invisible-glare in Dark), progress bar
            // (per-theme bar so bar-vs-track stays >=3:1 everywhere)
            // and input hover border (old #94A3B8 goes lighter than the
            // strengthened resting InputBorderBrush in light themes).
            ["RowHoverBrush"] = "#EAF2FB",
            ["OpenBtnBgBrush"] = "#FFF7E8", ["OpenBtnBorderBrush"] = "#F3D9AE",
            ["OpenBtnFgBrush"] = "#D97A16", ["OpenBtnHoverBrush"] = "#FDF0D5",
            ["ProgressBarBrush"] = "#0B57D0", ["HoverBorderBrush"] = "#6E8299",
            ["HeaderGradient:0"] = "#083B8A", ["HeaderGradient:1"] = "#0F6CBD", ["HeaderGradient:2"] = "#2B8FE8",
            ["BannerGradient:0"] = "#0B2A5B", ["BannerGradient:1"] = "#0F6CBD",
        },
        ["Dark"] = new()
        {
            ["BgBrush"] = "#1B1F27", ["PanelBrush"] = "#232833", ["CardBrush"] = "#232833",
            ["BorderBrush"] = "#333B4A", ["InputBorderBrush"] = "#4E5A70", ["LineBrush"] = "#333B4A",
            ["HoverBrush"] = "#34405A",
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
            // v0.42: HTML button + not-detected-row colours —
            // per theme from the muted/border tones, so the
            // not-detected rows read faded in every theme
            // while the logo IMAGES stay brand-coloured.
            ["BtnLightHoverBrush"] = "#34405A", ["MiniBtnBgBrush"] = "#2C3444",
            ["MiniBtnBorderHoverBrush"] = "#4A5568",
            ["PillOffBgBrush"] = "#333B4A", ["PillOffFgBrush"] = "#9AA8C0",
            // v0.44: row hover / Open buttons / progress bar / input
            // hover border (see LightBlue block for the why). Dark
            // HoverBrush + BtnLightHoverBrush strengthened #2C3444 ->
            // #34405A (hover/card 1.18 -> 1.42:1); #38445C was measured
            // and rejected — it drops the TabNew '+' glyph to 2.88:1.
            // Dark Open buttons stay amber-family: warm dark bg, muted
            // amber border, bright amber text (7.36:1 on the bg).
            ["RowHoverBrush"] = "#34405A",
            ["OpenBtnBgBrush"] = "#3D2E12", ["OpenBtnBorderBrush"] = "#8A6D1B",
            ["OpenBtnFgBrush"] = "#F5B74B", ["OpenBtnHoverBrush"] = "#554522",
            ["ProgressBarBrush"] = "#2B8FE8", ["HoverBorderBrush"] = "#7C8DB0",
            ["HeaderGradient:0"] = "#0E1320", ["HeaderGradient:1"] = "#16406E", ["HeaderGradient:2"] = "#1D5C96",
            ["BannerGradient:0"] = "#0E1320", ["BannerGradient:1"] = "#16406E",
        },
        ["Green"] = new()
        {
            ["BgBrush"] = "#EAF6F3", ["PanelBrush"] = "#FFFFFF", ["CardBrush"] = "#FFFFFF",
            ["BorderBrush"] = "#D5E8E2", ["InputBorderBrush"] = "#97BFAE", ["LineBrush"] = "#D5E8E2",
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
            // v0.42: HTML button + not-detected-row colours —
            // per theme from the muted/border tones, so the
            // not-detected rows read faded in every theme
            // while the logo IMAGES stay brand-coloured.
            ["BtnLightHoverBrush"] = "#F2F8F5", ["MiniBtnBgBrush"] = "#FFFFFF",
            ["MiniBtnBorderHoverBrush"] = "#B8D8CF",
            ["PillOffBgBrush"] = "#D5E8E2", ["PillOffFgBrush"] = "#5B7A6E",
            // v0.44: row hover / Open buttons / progress bar / input
            // hover border (see LightBlue block for the why).
            ["RowHoverBrush"] = "#E3F2ED",
            ["OpenBtnBgBrush"] = "#FFF7E8", ["OpenBtnBorderBrush"] = "#F3D9AE",
            ["OpenBtnFgBrush"] = "#D97A16", ["OpenBtnHoverBrush"] = "#FDF0D5",
            ["ProgressBarBrush"] = "#0B6B5C", ["HoverBorderBrush"] = "#639383",
            ["HeaderGradient:0"] = "#095C4F", ["HeaderGradient:1"] = "#0E7C6B", ["HeaderGradient:2"] = "#14A085",
            ["BannerGradient:0"] = "#0B3D33", ["BannerGradient:1"] = "#0E7C6B",
        },
        ["Amber"] = new()
        {
            // v0.31 clean mockup palette (approved all-tabs mockup,
            // dashboard-clean-redesign.html :root tokens, verbatim):
            // Bg #F6F0E4, Sidebar #3A2A1C, HeaderGradient #C85A10->#8A3D06,
            // Text #2B2118, Muted #6B5B4C, Amber accent #F5A623,
            // Green #16A34A, Purple #7C3AED, tints #FDF0D5/#E6F7EC/
            // #FFF1DE/#F1EAFE. Pill values stay the v0.16 HTML-palette
            // values pinned by check-pills.ps1 (#FEF3E2/#B45309,
            // #EEF1F5/#5F6368, PillGreenFg #137333) — one hex step from
            // the mockup (#FFF1DE/#B25E09/#F1EBDD/#128A3E), visually
            // identical; changing them would break the pill gate.
            ["BgBrush"] = "#F6F0E4", ["PanelBrush"] = "#FFFFFF", ["CardBrush"] = "#FFFFFF",
            ["BorderBrush"] = "#EDE4D3", ["InputBorderBrush"] = "#C9B78E", ["LineBrush"] = "#F3EBDA",
            ["HoverBrush"] = "#FFF7E8",
            ["AmberBrush"] = "#C85A10", ["AmberHoverBrush"] = "#D96C1B", ["AmberPressedBrush"] = "#8A3D06",
            ["AmberTintBrush"] = "#FDF0D5",
            ["TextBrush"] = "#2B2118", ["MutedBrush"] = "#6B5B4C", ["LabelTextBrush"] = "#6B5B4C",
            ["CardTitleBrush"] = "#2B2118",
            ["GreenBrush"] = "#16A34A", ["GreenLightBrush"] = "#16A34A",
            ["RedBrush"] = "#C0392B", ["RedLightBrush"] = "#B3261E",
            ["SidebarBrush"] = "#3A2A1C", ["SidebarDarkBrush"] = "#2A1D10",
            ["SidebarHoverBrush"] = "#12F6F0E8", ["SidebarMutedBrush"] = "#D9C8B2",
            ["OrangeBrush"] = "#C85A10", ["OrangeTintBrush"] = "#FFF1DE",
            ["PurpleBrush"] = "#7C3AED", ["PurpleTintBrush"] = "#F1EAFE",
            ["BlueBrush"] = "#C85A10", ["TintBlueBrush"] = "#FDF0D5", ["TintGreenBrush"] = "#E6F7EC",
            ["TintOrangeBrush"] = "#FFF1DE", ["TintPurpleBrush"] = "#F1EAFE",
            ["NoteAmberBgBrush"] = "#FFF7E6", ["NoteAmberBorderBrush"] = "#F5D48B",
            ["NoteBlueBgBrush"] = "#FFF7E8", ["NoteBlueBorderBrush"] = "#EAD9B8",
            ["PillGreenBgBrush"] = "#E6F7EC", ["PillGreenFgBrush"] = "#137333",
            ["PillBlueBgBrush"] = "#E6F0FE", ["PillBlueFgBrush"] = "#0B57D0",
            ["PillOrangeBgBrush"] = "#FEF3E2", ["PillOrangeFgBrush"] = "#B45309",
            ["PillGreyBgBrush"] = "#EEF1F5", ["PillGreyFgBrush"] = "#5F6368",
            ["PillRedBgBrush"] = "#FDECEC", ["PillRedFgBrush"] = "#B3261E",
            ["PillPurpleBgBrush"] = "#F1EAFE", ["PillPurpleFgBrush"] = "#6D28D9",
            ["SubtleBgBrush"] = "#FFFDF8", ["TintBgBrush"] = "#FFF7E8", ["NoteTextBrush"] = "#6B5B4C",
            ["SidebarPanelBrush"] = "#463322", ["SuccessDarkBrush"] = "#128A3E",
            ["ReadyBgBrush"] = "#E6F7EC", ["ReadyBorderBrush"] = "#BDE8CB",
            ["WarningTextBrush"] = "#6B4E00", ["LightTextBrush"] = "#FFDDB8",
            ["TintPanelBrush"] = "#F3E7D3", ["TabChipBrush"] = "#FFF7E8",
            ["DangerBgBrush"] = "#FEF2F2", ["DangerBorderBrush"] = "#FCA5A5",
            ["DangerHoverBrush"] = "#FEE2E2", ["DangerPressedBrush"] = "#FECACA",
            ["GreenPressedBrush"] = "#128A3E", ["PurplePressedBrush"] = "#6D28D9",
            ["NavPressedBrush"] = "#463322", ["HeaderHoverBrush"] = "#24FFFFFF",
            ["HeaderPressedBrush"] = "#8A3D06",
            // v0.42: HTML button + not-detected-row colours —
            // per theme from the muted/border tones, so the
            // not-detected rows read faded in every theme
            // while the logo IMAGES stay brand-coloured.
            ["BtnLightHoverBrush"] = "#FFFBF1", ["MiniBtnBgBrush"] = "#FFFDF8",
            ["MiniBtnBorderHoverBrush"] = "#EAD9B8",
            ["PillOffBgBrush"] = "#F1EBDD", ["PillOffFgBrush"] = "#9A8874",
            // v0.44: row hover / Open buttons / progress bar / input
            // hover border (see LightBlue block for the why). Amber
            // values are the HTML values (RowHover #FFFBF2, OpenBtn
            // #FFF7E8/#F3D9AE/#D97A16/#FDF0D5, ProgressBar #C85A10);
            // InputBorderBrush strengthened #EDE4D3 -> #C9B78E
            // (1.26 -> 1.97:1 on white) — the old value equalled the
            // card BorderBrush and the field edge all but vanished.
            ["RowHoverBrush"] = "#FFFBF2",
            ["OpenBtnBgBrush"] = "#FFF7E8", ["OpenBtnBorderBrush"] = "#F3D9AE",
            ["OpenBtnFgBrush"] = "#D97A16", ["OpenBtnHoverBrush"] = "#FDF0D5",
            ["ProgressBarBrush"] = "#C85A10", ["HoverBorderBrush"] = "#8A7A52",
            ["HeaderGradient:0"] = "#C85A10", ["HeaderGradient:1"] = "#A64E0B", ["HeaderGradient:2"] = "#8A3D06",
            ["BannerGradient:0"] = "#5A3418", ["BannerGradient:1"] = "#3A2A1C",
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

    // Applies the theme LIVE by REPLACING the resource entries.
    // Unknown keys fall back to LightBlue (see NormalizeKey). Safe to
    // call before any window exists (Application.Current may be null
    // in unit tests — then it only records Current).
    //
    // v0.25 — NEVER mutate a looked-up brush: the shared instances
    // are frozen once styles seal (the 0.18 mutate design threw
    // InvalidOperationException on the first theme change, every
    // theme). Every palette entry is replaced with a FRESH object —
    // a new SolidColorBrush per brush key, a new LinearGradientBrush
    // per gradient (stops rebuilt from the palette at the old
    // offsets, StartPoint/EndPoint copied from the old brush).
    // References re-resolve because XAML uses {DynamicResource}
    // for every palette brush/gradient (FontService's font pattern).
    public static void Apply(string? key)
    {
        var norm = NormalizeKey(key);
        Current = norm;
        var app = Application.Current;
        if (app == null) return;
        var palette = Palettes[norm];
        var gradientStops = new Dictionary<string, List<(int Index, Color Color)>>();
        foreach (var kv in palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(kv.Value);
            if (kv.Key.Contains(':'))
            {
                // Gradient stop: "HeaderGradient:1" — collected below,
                // then rebuilt as a fresh brush (never mutated in place).
                var parts = kv.Key.Split(':');
                if (int.TryParse(parts[1], out var idx))
                {
                    if (!gradientStops.TryGetValue(parts[0], out var list))
                        gradientStops[parts[0]] = list = new List<(int, Color)>();
                    list.Add((idx, color));
                }
            }
            else
            {
                // REPLACE the dictionary entry with a fresh brush —
                // the old instance may be frozen (style-sealed), and a
                // frozen Freezable can never be mutated or unfrozen.
                app.Resources[kv.Key] = new SolidColorBrush(color);
            }
        }
        foreach (var (name, stops) in gradientStops)
        {
            var old = app.TryFindResource(name) as LinearGradientBrush;
            var sorted = stops.OrderBy(s => s.Index).ToList();
            var fresh = new LinearGradientBrush
            {
                StartPoint = old?.StartPoint ?? new Point(0, 0),
                EndPoint = old?.EndPoint ?? new Point(1, 0),
            };
            for (var i = 0; i < sorted.Count; i++)
            {
                // Offset comes from the old stop at the same index
                // (HeaderGradient 0/0.55/1, BannerGradient 0/1); if the
                // old brush is missing, space the stops evenly.
                var offset = old != null && sorted[i].Index < old.GradientStops.Count
                    ? old.GradientStops[sorted[i].Index].Offset
                    : (sorted.Count > 1 ? (double)i / (sorted.Count - 1) : 0);
                fresh.GradientStops.Add(new GradientStop(sorted[i].Color, offset));
            }
            app.Resources[name] = fresh;
        }

        // v0.51 (Item 4): the selected DataGrid row rendered Windows
        // BLUE — the row style's IsSelected trigger sets TintBgBrush
        // on the row, but the selection itself is painted by the
        // system HighlightBrush at the cell/selection layer, which
        // the row trigger never reaches. Override the four system
        // selection brushes with the theme's own tint + text colours,
        // so every grid (and list) selects in the clean design, in
        // every theme — Amber #FFF7E8, Light Blue #F4F9FF, Dark
        // #202634, Green #EFF7F3, all with the theme's text colour.
        // Runs on every theme change, like the palette above.
        var selBg = (Color)ColorConverter.ConvertFromString(palette["TintBgBrush"]);
        var selFg = (Color)ColorConverter.ConvertFromString(palette["TextBrush"]);
        app.Resources[SystemColors.HighlightBrushKey] = new SolidColorBrush(selBg);
        app.Resources[SystemColors.HighlightTextBrushKey] = new SolidColorBrush(selFg);
        app.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = new SolidColorBrush(selBg);
        app.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = new SolidColorBrush(selFg);
    }
}
