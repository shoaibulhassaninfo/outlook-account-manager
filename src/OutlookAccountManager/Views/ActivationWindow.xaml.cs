using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
        UpdateKeyPreview();
    }

    private async void ActivateBtn_Click(object sender, RoutedEventArgs e) => await ActivateAsync();

    private async void KeyBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await ActivateAsync();
    }

    // v0.24: live preview of the key exactly as it will be sent
    // (NormalizeKey = trim + upper-case — the same value ActivateAsync
    // sends). A plain TextBlock: the same mechanism as the prompt
    // text, which renders at full size on his machine — so he can
    // compare it character-by-character with the dashboard BEFORE
    // activating, and see at once if he pasted a masked or wrong key.
    // Window-only screen text, never logged.
    private void KeyBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateKeyPreview();

    private void UpdateKeyPreview()
    {
        KeyPreviewText.Text = string.IsNullOrWhiteSpace(KeyBox.Text)
            ? ""
            : L.T("Lic_KeyPreview") + " " + LicenseService.NormalizeKey(KeyBox.Text);
    }

    // Key (v0.23): ONE plain-text TextBox, always visible — no masked
    // box, no eye toggle. A license key is not a password, and the
    // 0.22 toggle only confused things (his 0.22 screenshot STILL
    // showed dots). The key is read straight from KeyBox.
    private void FocusKeyForRetry()
    {
        KeyBox.Focus();
        KeyBox.CaretIndex = KeyBox.Text.Length;
    }

    private async Task ActivateAsync()
    {
        var key = KeyBox.Text;
        if (string.IsNullOrWhiteSpace(key)) { StatusText.Text = L.T("Lic_Prompt"); return; }
        ActivateBtn.IsEnabled = false;
        TestConnBtn.IsEnabled = false;
        KeyBox.IsEnabled = false;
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
        // v0.23: "invalid" means the SERVER answered and the key is
        // not in the dashboard's Keys table (his 0.22 test: the server
        // was reached on the system + direct routes, yet activation
        // still said Invalid key — even after he deleted and
        // re-created the key). Show the 3-step guidance under the
        // reason + the key exactly as it was sent, so he can compare
        // it with the dashboard. The attempted key goes ONLY in this
        // window's DetailText (transient screen text) — NEVER into
        // result.Detail or the logs: the key lives only in Credential
        // Manager (standing rule).
        var detailLines = new System.Collections.Generic.List<string>();
        if (LicenseService.ShowsInvalidHelp(result.Reason))
        {
            if (result.Reason == "invalid")
                StatusText.Text += "\n" + L.T("Lic_InvalidHelp");
            detailLines.Add(L.T("Lic_AttemptedKey") + " " + LicenseService.NormalizeKey(key));
        }
        // v0.22: the REAL failure text under the reason — route + the
        // sanitized exception (proxy credentials stripped in the
        // service, never in the UI or the logs). When EVERY route
        // failed, add the firewall hint: if the browser reaches
        // Supabase but no app route does, Windows Firewall /
        // antivirus is the likely blocker (hint only — the app never
        // touches the firewall itself).
        if (!string.IsNullOrEmpty(result.Detail))
            detailLines.Add(L.T("Lic_Detail") + " " + result.Detail);
        if (_license.LastAllRoutesFailed)
            detailLines.Add(L.T("Lic_FirewallHint"));
        DetailText.Text = string.Join("\n", detailLines);
        ActivateBtn.IsEnabled = true;
        TestConnBtn.IsEnabled = true;
        KeyBox.IsEnabled = true;
        FocusKeyForRetry();
    }

    // v0.22: connection test — one line per route (system proxy /
    // direct / configured, v0.23 order): OK + "server reached", or the
    // reason text + the sanitized detail, so the cause is visible on
    // screen.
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
