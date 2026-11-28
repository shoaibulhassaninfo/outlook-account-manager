using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace OutlookAccountManager.Services;

/// <summary>
/// v0.16 Task 1 — bound list icons (BrowserRow / RecentFile / LogEntry).
/// The models carry a plain KEY ("Globe", "Success", ...) instead of an
/// emoji string; this converter turns the key into the drawn geometry and
/// its HTML colour. No font glyph is involved anywhere.
/// </summary>
public sealed class IconBrushConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string key) return null;
        if (parameter is string p && p == "Geometry")
        {
            // Keys are NOT geometry names: Success/Error/Excel/Text have
            // no GeoSuccess/GeoError/GeoExcel/GeoText resource — map them
            // explicitly, otherwise the bound icon renders invisible.
            var geoKey = key switch
            {
                "Success" => "GeoCheck",
                "Warning" => "GeoWarning",
                "Error" => "GeoClose",
                "Info" => "GeoInfo",
                "Globe" => "GeoGlobe",
                "Desktop" => "GeoDesktop",
                "Excel" => "GeoBarChart",
                "Text" => "GeoPage",
                _ => "Geo" + key,
            };
            if (Application.Current?.TryFindResource(geoKey) is Geometry geo) return geo;
            return null;
        }
        var hex = key switch
        {
            "Success" => "#16A34A",
            "Warning" => "#D97706",
            "Error" => "#D13438",
            "Info" => "#0B57D0",
            "Globe" => "#0F6CBD",
            "Desktop" => "#0F6CBD",
            "Excel" => "#16A34A",
            "Text" => "#5B6B84",
            _ => "#0F6CBD",
        };
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
