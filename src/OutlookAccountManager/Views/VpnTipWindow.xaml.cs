using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace OutlookAccountManager.Views;

// v0.29 (Item 3): premium VPN pop-up, EXACTLY the approved mockup
// (artifact vpn-block-pop-up-mockups, updated version — Shoaib 👍
// 2026-11-30 03:33 EST). The old generic MessageBox had a plain
// Windows title bar, a generic "i" icon, and a cut-off button
// ("Got it — I'll u..."). This window: borderless 436px card,
// radius 14, gradient header (#DEEBFB -> #EFF6FE) with a 46px
// white icon circle + shield, VPN recommendation as its own blue
// card, no-guarantee as a small muted note, Edge as its own row
// with a blue "e" badge, amber reason pill on the block variant,
// [Later] auto-width left + gradient primary flex:1 right.
// Copy comes from the EXISTING i18n keys, unchanged — the message
// is split into its paragraphs (VPN card / note) and, on a block,
// its first sentence (block message) + the rest (VPN card), so no
// key text was invented or reworded. The block title keeps its key
// (Title_BlockedVpn: "Use a VPN — account blocked") and the block
// primary keeps its key (Btn_BlockedVpnOk) — the mockup shows the
// tip's wording there, but the parent's "keys wahi" rule + the
// check-block-mitigation pin keep the block's own labels; layout,
// sizes, colours, order and fit match the mockup exactly.
// Position: centred on the owner, then 41px BELOW centre (mockup
// scrim padding 108 top / 26 bottom -> (108-26)/2), clamped to the
// work area. Frequency rules live in MainWindow, untouched here.
public partial class VpnTipWindow : Window
{
    // v0.29 (Item 3): below-centre offset, from the mockup scrim
    // (108 top / 26 bottom) — pinned by the gate.
    private const double BelowCenterOffset = 41;

    private VpnTipWindow(string title, string message, string edgeLine, string primaryText,
        string? secondaryText, bool isBlocked, string? reasonLabel, string? sourcePill, string? boldFragment)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        SetMessageParts(message, isBlocked, boldFragment);
        SetEdgeText(edgeLine);
        PrimaryText.Text = primaryText;
        if (isBlocked)
        {
            // Red shield for a block, reason pill visible.
            IconPath.Fill = new SolidColorBrush(Color.FromRgb(0xD1, 0x34, 0x38));
            ReasonLabel.Text = reasonLabel ?? "";
            ReasonPill.Text = sourcePill ?? "";
            ReasonRow.Visibility = Visibility.Visible;
            // MsgText visibility is owned by SetMessageParts (it stays
            // collapsed when the first paragraph is a single sentence
            // and doubles as the VPN card).
            SecondaryText.Text = secondaryText ?? "";
            SecondaryBtn.Visibility = Visibility.Visible;
        }
        else
        {
            // Blue shield for the daily / activation tip: one primary
            // button, full width (no "Baad mein" here — the tip is
            // advice, not a blocked event).
            IconPath.Fill = new SolidColorBrush(Color.FromRgb(0x0F, 0x6C, 0xBD));
            ReasonRow.Visibility = Visibility.Collapsed;
            MsgText.Visibility = Visibility.Collapsed;
            SecondaryBtn.Visibility = Visibility.Collapsed;
            Grid.SetColumnSpan(PrimaryBtn, 2);
            PrimaryBtn.Margin = new Thickness(0);
        }
        // Borderless window: drag from anywhere that is not a button.
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        };
        Loaded += (_, _) => PositionBelowCenter();
    }

    // Daily / after-activation tip: one button.
    public static void ShowTip(Window owner, string title, string message, string edgeLine, string okText)
    {
        var w = new VpnTipWindow(title, message, edgeLine, okText, null, false, null, null, null) { Owner = owner };
        w.ShowDialog();
    }

    // Block pop-up: primary + "Baad mein". True only when the primary
    // button was pressed (Later = false; there is no X button — the
    // mockup closes on a button, like a MessageBox).
    public static bool ShowBlocked(Window owner, string title, string message, string edgeLine,
        string okText, string laterText, string reasonLabel, string sourcePill, string boldFragment)
    {
        var w = new VpnTipWindow(title, message, edgeLine, okText, laterText, true, reasonLabel, sourcePill, boldFragment) { Owner = owner };
        return w.ShowDialog() == true;
    }

    // The message keys carry two paragraphs separated by a blank
    // line: [0] the VPN recommendation (+ the block sentence first
    // on a block), [1] the no-guarantee note. The mockup renders
    // them as separate blocks, so split here — the keys stay
    // byte-identical in every language (all four have the blank
    // line). A translation without the split degrades gracefully:
    // the whole message becomes the VPN card and the note hides.
    private void SetMessageParts(string message, bool isBlocked, string? boldFragment)
    {
        var paras = (message ?? "").Split(new[] { "\r\n\r\n", "\n\n" }, StringSplitOptions.RemoveEmptyEntries);
        var first = paras.Length > 0 ? paras[0].Trim() : "";
        var note = paras.Length > 1 ? paras[1].Trim() : "";
        string vpn;
        if (isBlocked)
        {
            // First sentence = the block message ("Use a VPN —
            // Microsoft blocked this account creation on {0}."),
            // the rest = the VPN card. Sentence end is '.' or the
            // Bengali danda '।' (or '!' / '?') followed by a space
            // or the end — the same rule in all four languages.
            var (msg, rest) = SplitFirstSentence(first);
            vpn = rest;
            SetBoldFragment(MsgText, msg, boldFragment);
            if (string.IsNullOrEmpty(vpn)) { vpn = msg; MsgText.Visibility = Visibility.Collapsed; }
            else MsgText.Visibility = Visibility.Visible;
        }
        else
        {
            vpn = first;
        }
        SetBoldFirstSentence(VpnText, vpn);
        if (string.IsNullOrEmpty(note)) NoteText.Visibility = Visibility.Collapsed;
        else { NoteText.Visibility = Visibility.Visible; NoteText.Text = note; }
    }

    // "Rest" is a reserved ValueTuple element name (CS8126), so
    // the remainder is "Remainder" — callers destructure
    // positionally, so this rename changes no call site.
    private static (string First, string Remainder) SplitFirstSentence(string text)
    {
        if (string.IsNullOrEmpty(text)) return ("", "");
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if ((c == '.' || c == '।' || c == '!' || c == '?') && (i + 1 >= text.Length || text[i + 1] == ' ' || text[i + 1] == '\n'))
                return (text[..(i + 1)], text[(i + 1)..].Trim());
        }
        return (text, "");
    }

    // Bold the first sentence (mockup: "Use a VPN — any VPN is
    // fine." is navy + bold, the rest plain). A one-sentence card
    // bolds the whole sentence — that IS its first sentence.
    private void SetBoldFirstSentence(TextBlock tb, string text)
    {
        tb.Inlines.Clear();
        if (string.IsNullOrEmpty(text)) { tb.Text = ""; return; }
        var (first, rest) = SplitFirstSentence(text);
        if (string.IsNullOrEmpty(rest)) { tb.Inlines.Add(new Run(text) { FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("SidebarBrush") }); return; }
        tb.Inlines.Add(new Run(first) { FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("SidebarBrush") });
        tb.Inlines.Add(new Run(" " + rest));
    }

    // Bold one fragment inside the text (the block message's source:
    // "your proxy" / "your system IP" / "a free IP"). Falls back to
    // plain text when the fragment is absent.
    private static void SetBoldFragment(TextBlock tb, string text, string? fragment)
    {
        tb.Inlines.Clear();
        if (string.IsNullOrEmpty(text)) { tb.Text = ""; return; }
        if (string.IsNullOrEmpty(fragment)) { tb.Text = text; return; }
        var idx = text.IndexOf(fragment, StringComparison.Ordinal);
        if (idx < 0) { tb.Text = text; return; }
        if (idx > 0) tb.Inlines.Add(new Run(text[..idx]));
        tb.Inlines.Add(new Run(fragment) { FontWeight = FontWeights.Bold, Foreground = (Brush)tb.FindResource("SidebarBrush") });
        if (idx + fragment.Length < text.Length) tb.Inlines.Add(new Run(text[(idx + fragment.Length)..]));
    }

    // The Edge line as its own row, with "Microsoft Edge" bolded
    // like the mockup. Falls back to plain text when the brand
    // string is absent (a translation without it).
    private void SetEdgeText(string edgeLine)
    {
        EdgeText.Inlines.Clear();
        const string brand = "Microsoft Edge";
        // Normalize once: the null-coalescing below also silences
        // the CS8602 the compiler raised on the direct indexing.
        edgeLine ??= "";
        var idx = edgeLine.IndexOf(brand, StringComparison.Ordinal);
        if (idx < 0) { EdgeText.Text = edgeLine; return; }
        if (idx > 0) EdgeText.Inlines.Add(new Run(edgeLine[..idx]));
        EdgeText.Inlines.Add(new Run(brand) { FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("SidebarBrush") });
        if (idx + brand.Length < edgeLine.Length) EdgeText.Inlines.Add(new Run(edgeLine[(idx + brand.Length)..]));
    }

    // Centred on the owner, then BelowCenterOffset down — never
    // top-anchored — clamped inside the work area so a small screen
    // can never push it off-screen.
    private void PositionBelowCenter()
    {
        try
        {
            var area = SystemParameters.WorkArea;
            double cx, cy, ow, oh;
            if (Owner != null) { cx = Owner.Left; cy = Owner.Top; ow = Owner.Width; oh = Owner.Height; }
            else { cx = area.Left; cy = area.Top; ow = area.Width; oh = area.Height; }
            Left = cx + (ow - ActualWidth) / 2;
            Top = cy + (oh - ActualHeight) / 2 + BelowCenterOffset;
            Left = Math.Max(area.Left + 8, Math.Min(Left, area.Right - ActualWidth - 8));
            Top = Math.Max(area.Top + 8, Math.Min(Top, area.Bottom - ActualHeight - 8));
        }
        catch { /* a failed position must never block the pop-up */ }
    }

    private void PrimaryBtn_Click(object s, RoutedEventArgs e) { try { DialogResult = true; } catch { Close(); } }
    private void SecondaryBtn_Click(object s, RoutedEventArgs e) { try { DialogResult = false; } catch { Close(); } }
}
