using System;
using System.Windows;
using System.Windows.Input;
using OutlookAccountManager.Services;

namespace OutlookAccountManager.Views;

// v0.55 (Item 1): ONE-TIME pop-up about the new 2FA mode setting
// (Auto / Manual) — Shoaib's instruction (2026-12-15): after this
// update, the first time ANY user opens the app, tell them about
// the new setting and ask whether they want Two Factor manual or
// auto, with a button that redirects to the Settings page (the 2FA
// mode option highlighted there) and a "Baad mein" dismiss so
// nobody is trapped. The shown-once flag lives in settings.json
// (AppSettings.TwoFactorModePopupShown); MainWindow owns the
// frequency rule and the Settings redirect — this window only
// reports which button was pressed. Same borderless card language
// as VpnTipWindow (centred on the owner, clamped to the work area).
public partial class TwoFactorModeTipWindow : Window
{
    private TwoFactorModeTipWindow()
    {
        InitializeComponent();
        Title = L.T("Title_TwoFactorModeTip");
        TitleText.Text = L.T("Title_TwoFactorModeTip");
        BodyText.Text = L.T("Msg_TwoFactorModeTip");
        LaterText.Text = L.T("Btn_TwoFactorModeLater");
        SettingsText.Text = L.T("Btn_TwoFactorModeSettings");
        // Borderless window: drag from anywhere that is not a button.
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        };
        Loaded += (_, _) => PositionCentered();
    }

    // True = "Settings kholo" (redirect to Settings > General with
    // the 2FA mode option highlighted); false = "Baad mein".
    public static bool ShowTip(Window owner)
    {
        var w = new TwoFactorModeTipWindow { Owner = owner };
        return w.ShowDialog() == true;
    }

    private void PositionCentered()
    {
        try
        {
            var area = SystemParameters.WorkArea;
            double cx, cy, ow, oh;
            if (Owner != null) { cx = Owner.Left; cy = Owner.Top; ow = Owner.Width; oh = Owner.Height; }
            else { cx = area.Left; cy = area.Top; ow = area.Width; oh = area.Height; }
            Left = cx + (ow - ActualWidth) / 2;
            Top = cy + (oh - ActualHeight) / 2;
            Left = Math.Max(area.Left + 8, Math.Min(Left, area.Right - ActualWidth - 8));
            Top = Math.Max(area.Top + 8, Math.Min(Top, area.Bottom - ActualHeight - 8));
        }
        catch { /* a failed position must never block the pop-up */ }
    }

    private void SettingsBtn_Click(object s, RoutedEventArgs e) { try { DialogResult = true; } catch { Close(); } }
    private void LaterBtn_Click(object s, RoutedEventArgs e) { try { DialogResult = false; } catch { Close(); } }
}
