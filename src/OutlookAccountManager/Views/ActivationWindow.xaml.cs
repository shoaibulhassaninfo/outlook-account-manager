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

    private async Task ActivateAsync()
    {
        var key = KeyBox.Text;
        if (string.IsNullOrWhiteSpace(key)) { StatusText.Text = L.T("Lic_Prompt"); return; }
        ActivateBtn.IsEnabled = false;
        KeyBox.IsEnabled = false;
        StatusText.Text = L.T("Lic_Activating");
        var result = await _license.ActivateAsync(key);
        if (result.Ok)
        {
            IsActivated = true;
            DialogResult = true;
            Close();
            return;
        }
        StatusText.Text = ReasonText(result.Reason, result.DevicesUsed, result.DeviceLimit);
        ActivateBtn.IsEnabled = true;
        KeyBox.IsEnabled = true;
        KeyBox.Focus();
        KeyBox.SelectAll();
    }

    // Server reason code -> human text (Roman Urdu + English via i18n).
    // "offline" here means the activate call itself had no network.
    private string ReasonText(string reason, int used, int limit) => reason switch
    {
        "invalid" or "invalid_shape" => L.T("Lic_Invalid"),
        "revoked" => L.T("Lic_Revoked"),
        "expired" => L.T("Lic_Expired"),
        "limit_reached" => L.T("Lic_LimitReached", used, limit),
        "not_bound" => L.T("Lic_NotBound"),
        "offline" => L.T("Lic_Offline"),
        _ => L.T("Lic_Invalid"),
    };
}
