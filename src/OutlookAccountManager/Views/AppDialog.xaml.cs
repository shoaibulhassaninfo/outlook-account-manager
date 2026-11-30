using System.Windows;
using System.Windows.Media;
using OutlookAccountManager.Services;

namespace OutlookAccountManager.Views;

/// <summary>
/// Styled modal dialog (v0.10) — the single replacement for every default
/// Windows MessageBox in the app. Same result semantics as MessageBox
/// (OK / OKCancel / YesNo / YesNoCancel, MessageBoxResult), so call sites
/// keep their existing comparisons. Closing with X returns the same
/// result a MessageBox would (OK for OK, Cancel for OKCancel/YesNoCancel,
/// No for YesNo).
/// v0.27 (Item 5): optional custom button labels (okText/cancelText) —
/// a pop-up can say "VPN use karo — samajh gaya" / "Baad mein" instead
/// of the generic OK/Cancel. Null = the standard localized label.
/// </summary>
public partial class AppDialog : Window
{
    public MessageBoxResult Result { get; private set; }

    public AppDialog(string message, string title, MessageBoxButton button, MessageBoxImage image,
        string? okText = null, string? cancelText = null)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;

        // v0.16 Task 1 — the icon is a drawn Path (no font glyph): warning
        // = triangle with "!", error = drawn X, question = ring + ASCII
        // "?" (ASCII renders everywhere), information = drawn info circle.
        // v0.18 (Item 8): colours come from PillBrushes (live theme
        // brushes), not hardcoded hex — the dialog icon follows the theme.
        string geoKey, letter;
        SolidColorBrush fg, bg;
        switch (image)
        {
            case MessageBoxImage.Warning:
                geoKey = "GeoWarning"; letter = ""; fg = PillBrushes.OrangeFg; bg = PillBrushes.OrangeBg; break;
            case MessageBoxImage.Error:
                geoKey = "GeoClose"; letter = ""; fg = PillBrushes.RedFg; bg = PillBrushes.RedBg; break;
            case MessageBoxImage.Question:
                geoKey = "GeoCircleRing"; letter = "?"; fg = PillBrushes.BlueFg; bg = PillBrushes.BlueBg; break;
            default: // Information / None
                geoKey = "GeoInfo"; letter = ""; fg = PillBrushes.BlueFg; bg = PillBrushes.BlueBg; break;
        }
        IconPath.Data = (Geometry)FindResource(geoKey);
        IconPath.Fill = fg;
        IconText.Text = letter;
        IconText.Foreground = fg;
        IconText.Visibility = string.IsNullOrEmpty(letter) ? Visibility.Collapsed : Visibility.Visible;
        IconBorder.Background = bg;

        switch (button)
        {
            case MessageBoxButton.OK:
                Result = MessageBoxResult.OK;
                // v0.27 (Item 5): custom label, same rule as OKCancel.
                OkBtn.Content = string.IsNullOrEmpty(okText) ? L.T("Dlg_OK") : okText;
                OkBtn.Visibility = Visibility.Visible;
                OkBtn.IsDefault = true;
                break;
            case MessageBoxButton.OKCancel:
                Result = MessageBoxResult.Cancel;
                // v0.27 (Item 5): a custom OK label (e.g. "VPN use karo —
                // samajh gaya") replaces the generic OK; a custom Cancel
                // label (e.g. "Baad mein") replaces Cancel. Null = standard.
                OkBtn.Content = string.IsNullOrEmpty(okText) ? L.T("Dlg_OK") : okText;
                OkBtn.Visibility = Visibility.Visible;
                OkBtn.IsDefault = true;
                CancelBtn.Content = string.IsNullOrEmpty(cancelText) ? L.T("Dlg_Cancel") : cancelText;
                CancelBtn.Visibility = Visibility.Visible;
                CancelBtn.IsCancel = true;
                break;
            case MessageBoxButton.YesNo:
                Result = MessageBoxResult.No;
                YesBtn.Content = L.T("Dlg_Yes");
                YesBtn.Visibility = Visibility.Visible;
                YesBtn.IsDefault = true;
                NoBtn.Content = L.T("Dlg_No");
                NoBtn.Visibility = Visibility.Visible;
                NoBtn.IsCancel = true;
                break;
            case MessageBoxButton.YesNoCancel:
                Result = MessageBoxResult.Cancel;
                YesBtn.Content = L.T("Dlg_Yes");
                YesBtn.Visibility = Visibility.Visible;
                YesBtn.IsDefault = true;
                NoBtn.Content = L.T("Dlg_No");
                NoBtn.Visibility = Visibility.Visible;
                CancelBtn.Content = L.T("Dlg_Cancel");
                CancelBtn.Visibility = Visibility.Visible;
                CancelBtn.IsCancel = true;
                break;
            default:
                Result = MessageBoxResult.OK;
                OkBtn.Content = L.T("Dlg_OK");
                OkBtn.Visibility = Visibility.Visible;
                OkBtn.IsDefault = true;
                break;
        }
    }

    private void OkBtn_Click(object s, RoutedEventArgs e) { Result = MessageBoxResult.OK; Close(); }
    private void CancelBtn_Click(object s, RoutedEventArgs e) { Result = MessageBoxResult.Cancel; Close(); }
    private void YesBtn_Click(object s, RoutedEventArgs e) { Result = MessageBoxResult.Yes; Close(); }
    private void NoBtn_Click(object s, RoutedEventArgs e) { Result = MessageBoxResult.No; Close(); }
}
