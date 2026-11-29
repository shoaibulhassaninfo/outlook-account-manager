using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using OutlookAccountManager.Services;

namespace OutlookAccountManager.Views;

// Activation window (v0.20, FORAN LOCK): the app shows this FIRST
// when no valid key is stored, and no tab or function works until a
// key activates. Closing it without activating shuts the app down
// (MainWindow closes when the dialog returns false) — that is the
// lock, not a bug: Shoaib gives keys manually, no grace period.
public partial class ActivationWindow : Window
{
    private readonly LicenseService _license;
    // Named IsActivated (not Activated): Window already has an
    // Activated EVENT — a property named Activated would hide it
    // (CS0108) and the gate requires a 0-warning build.
    public bool IsActivated { get; private set; }

    public ActivationWindow(LicenseService license, string initialReason)
    {
        _license = license;
        InitializeComponent();
        // A failed validation hands its reason in so the user sees WHY
        // the app is asking again (expired / revoked / limit reached).
        // "not_activated" (first run) and "offline_expired" show the
        // plain prompt instead — no stale reason to confuse a new user.
        if (!string.IsNullOrEmpty(initialReason) && initialReason is not ("not_activated" or "offline_expired" or "ok"))
            StatusText.Text = ReasonText(initialReason, 0, 0);
        Loaded += (_, _) => KeyBox.Focus();
    }

    private async void ActivateBtn_Click(object sender, RoutedEventArgs e) => await ActivateAsync();

    private async void KeyBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await ActivateAsync();
    }

    // Key show / hide (v0.21): same PasswordBox + TextBox swap as the
    // MainWindow password fields, but the DEFAULT is the visible TextBox
    // — the key must be readable the moment it is pasted. The eye icon
    // shows the ACTION: slash while visible (tap to hide), open eye
    // while masked (tap to show). Paths are drawn geometries
    // (GeoEye / GeoEyeSlash), never a font glyph.
    private string GetKey() => KeyBox.Visibility == Visibility.Visible ? KeyBox.Text : KeyPassBox.Password;

    private void KeyEyeBtn_Click(object sender, RoutedEventArgs e) => ToggleKeyVisibility();

    private void SetEyeState(bool keyVisible)
    {
        KeyEyeShow.Visibility = keyVisible ? Visibility.Collapsed : Visibility.Visible;
        KeyEyeHide.Visibility = keyVisible ? Visibility.Visible : Visibility.Collapsed;
        KeyEyeBtn.ToolTip = L.T(keyVisible ? "Lic_HideKey" : "Lic_ShowKey");
    }

    // v0.22: NO auto-select-all anywhere. The 0.21 code selected the
    // whole key on toggle + on retry-focus, and with the missing
    // selection brushes that rendered dark-on-blue on his machine —
    // the key sat selected and unreadable. Paste now leaves the caret
    // at the end with NO selection; Ctrl+A still works natively.
    private void ToggleKeyVisibility()
    {
        if (KeyBox.Visibility == Visibility.Visible)
        {
            KeyPassBox.Password = KeyBox.Text;
            KeyBox.Visibility = Visibility.Collapsed;
            KeyPassBox.Visibility = Visibility.Visible;
            SetEyeState(false);
            KeyPassBox.Focus();
        }
        else
        {
            KeyBox.Text = KeyPassBox.Password;
            KeyPassBox.Visibility = Visibility.Collapsed;
            KeyBox.Visibility = Visibility.Visible;
            SetEyeState(true);
            KeyBox.Focus();
            KeyBox.CaretIndex = KeyBox.Text.Length;
        }
    }

    private void FocusKeyForRetry()
    {
        if (KeyBox.Visibility == Visibility.Visible)
        {
            KeyBox.Focus();
            KeyBox.CaretIndex = KeyBox.Text.Length;
        }
        else { KeyPassBox.Focus(); }
    }

    private async Task ActivateAsync()
    {
        var key = GetKey();
        if (string.IsNullOrWhiteSpace(key)) { StatusText.Text = L.T("Lic_Prompt"); return; }
        ActivateBtn.IsEnabled = false;
        TestConnBtn.IsEnabled = false;
        KeyBox.IsEnabled = false;
        KeyPassBox.IsEnabled = false;
        StatusText.Text = L.T("Lic_Activating");
        DetailText.Text = "";
        var result = await _license.ActivateAsync(key);
        if (result.Ok)
        {
            IsActivated = true;
            DialogResult = true;
            Close();
            return;
        }
        StatusText.Text = ReasonText(result.Reason, result.DevicesUsed, result.DeviceLimit);
        // v0.22: the REAL failure text under the reason — route + the
        // sanitized exception (proxy credentials stripped in the
        // service, never in the UI or the logs). When EVERY route
        // failed, add the firewall hint: if the browser reaches
        // Supabase but no app route does, Windows Firewall /
        // antivirus is the likely blocker (hint only — the app never
        // touches the firewall itself).
        var detail = string.IsNullOrEmpty(result.Detail) ? "" : L.T("Lic_Detail") + " " + result.Detail;
        if (_license.LastAllRoutesFailed)
            detail += (detail.Length > 0 ? "\n" : "") + L.T("Lic_FirewallHint");
        DetailText.Text = detail;
        ActivateBtn.IsEnabled = true;
        TestConnBtn.IsEnabled = true;
        KeyBox.IsEnabled = true;
        KeyPassBox.IsEnabled = true;
        FocusKeyForRetry();
    }

    // v0.22: connection test — one line per route (configured / system
    // proxy / direct): OK + "server reached", or the reason text + the
    // sanitized detail, so the cause is visible on screen.
    private async void TestConnBtn_Click(object sender, RoutedEventArgs e)
    {
        ActivateBtn.IsEnabled = false;
        TestConnBtn.IsEnabled = false;
        StatusText.Text = L.T("Lic_Testing");
        DetailText.Text = "";
        try
        {
            var results = await _license.TestConnectionAsync();
            var lines = new System.Collections.Generic.List<string>();
            // v0.22 (his evidence: he did not know which IP Mode was
            // set): first line is the CURRENT IP Mode, then one line
            // per route tried — so the cause is visible on screen.
            var mode = results.Count > 0 ? results[0].Mode : "";
            lines.Add(L.T("Ip_Mode") + ": " + L.T(LicenseService.IpModeI18nKey(mode)));
            var allFailed = results.Count > 0;
            foreach (var r in results)
            {
                if (r.Ok) allFailed = false;
                var route = L.T(LicenseService.RouteI18nKey(r.RouteKey));
                if (!string.IsNullOrEmpty(r.Mode)) route += " (" + L.T(LicenseService.IpModeI18nKey(r.Mode)) + ")";
                var outcome = r.Ok
                    ? L.T("Lic_ConnOk")
                    : L.T(LicenseService.ReasonI18nKey(r.Reason)) + (string.IsNullOrEmpty(r.Detail) ? "" : " — " + r.Detail);
                lines.Add((r.Ok ? "OK  " : "FAIL  ") + route + ": " + outcome);
            }
            if (allFailed) lines.Add(L.T("Lic_FirewallHint"));
            StatusText.Text = "";
            DetailText.Text = string.Join("\n", lines);
        }
        finally
        {
            ActivateBtn.IsEnabled = true;
            TestConnBtn.IsEnabled = true;
        }
    }

    // Server reason code -> human text (Roman Urdu + English via i18n).
    // The mapping lives in LicenseService.ReasonI18nKey so the
    // MainWindow license log shows the same text. v0.21 (Item 4):
    // network failures show their REAL cause (timeout / DNS / proxy
    // 407 / TLS / server) — "offline" only when no interface is up.
    private string ReasonText(string reason, int used, int limit) =>
        L.T(LicenseService.ReasonI18nKey(reason), used, limit);
}
