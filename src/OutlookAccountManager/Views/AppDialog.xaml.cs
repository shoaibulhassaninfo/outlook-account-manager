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
/// </summary>
public partial class AppDialog : Window
{
    public MessageBoxResult Result { get; private set; }

    public AppDialog(string message, string title, MessageBoxButton button, MessageBoxImage image)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;

        // v0.16 Task 1 — the icon is a drawn Path (no font glyph): warning
        // = triangle with "!", error = drawn X, question = ring + ASCII
        // "?" (ASCII renders everywhere), information = drawn info circle.
        string geoKey, letter, fg, bg;
        switch (image)
        {
            case MessageBoxImage.Warning:
                geoKey = "GeoWarning"; letter = ""; fg = "#E67E00"; bg = "#FEF3C7"; break;
            case MessageBoxImage.Error:
                geoKey = "GeoClose"; letter = ""; fg = "#D13438"; bg = "#FEE2E2"; break;
            case MessageBoxImage.Question:
                geoKey = "GeoCircleRing"; letter = "?"; fg = "#0F6CBD"; bg = "#DBEAFE"; break;
            default: // Information / None
                geoKey = "GeoInfo"; letter = ""; fg = "#0F6CBD"; bg = "#DBEAFE"; break;
        }
        IconPath.Data = (Geometry)FindResource(geoKey);
        IconPath.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fg));
        IconText.Text = letter;
        IconText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fg));
        IconText.Visibility = string.IsNullOrEmpty(letter) ? Visibility.Collapsed : Visibility.Visible;
        IconBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bg));

        switch (button)
        {
            case MessageBoxButton.OK:
                Result = MessageBoxResult.OK;
                OkBtn.Content = L.T("Dlg_OK");
                OkBtn.Visibility = Visibility.Visible;
                OkBtn.IsDefault = true;
                break;
            case MessageBoxButton.OKCancel:
                Result = MessageBoxResult.Cancel;
                OkBtn.Content = L.T("Dlg_OK");
                OkBtn.Visibility = Visibility.Visible;
                OkBtn.IsDefault = true;
                CancelBtn.Content = L.T("Dlg_Cancel");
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
