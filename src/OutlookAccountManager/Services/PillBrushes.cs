using System;
using System.Windows;
using System.Windows.Media;

namespace OutlookAccountManager.Services;

// Pill colours (v0.16 Task 2): the HTML palette lives in ONE place —
// App.xaml (PillGreenBg/PillGreenFg, PillBlueBg/PillBlueFg,
// PillOrangeBg/PillOrangeFg, PillGreyBg/PillGreyFg, PillRedBg/
// PillRedFg, PillPurpleBg/PillPurpleFg). Code-behind NEVER hardcodes
// a pill colour with Color.FromRgb anymore: it asks here, and this
// reads the App.xaml resource. The small fallback table below holds
// the SAME HTML values and only runs if the resource dictionary is
// unavailable (unit tests) — it is not a second palette.
public static class PillBrushes
{
    public static SolidColorBrush GreenBg => Brush("PillGreenBgBrush");
    public static SolidColorBrush GreenFg => Brush("PillGreenFgBrush");
    public static SolidColorBrush BlueBg => Brush("PillBlueBgBrush");
    public static SolidColorBrush BlueFg => Brush("PillBlueFgBrush");
    public static SolidColorBrush OrangeBg => Brush("PillOrangeBgBrush");
    public static SolidColorBrush OrangeFg => Brush("PillOrangeFgBrush");
    public static SolidColorBrush GreyBg => Brush("PillGreyBgBrush");
    public static SolidColorBrush GreyFg => Brush("PillGreyFgBrush");
    public static SolidColorBrush RedBg => Brush("PillRedBgBrush");
    public static SolidColorBrush RedFg => Brush("PillRedFgBrush");

    public static SolidColorBrush Brush(string key)
    {
        try
        {
            if (Application.Current?.TryFindResource(key) is SolidColorBrush found)
                return found;
        }
        catch { }
        // Fallback: the same HTML palette as App.xaml.
        return key switch
        {
            "PillGreenBgBrush" => new SolidColorBrush(Color.FromRgb(0xE6, 0xF7, 0xEC)),
            "PillGreenFgBrush" => new SolidColorBrush(Color.FromRgb(0x13, 0x73, 0x33)),
            "PillBlueBgBrush" => new SolidColorBrush(Color.FromRgb(0xE6, 0xF0, 0xFE)),
            "PillBlueFgBrush" => new SolidColorBrush(Color.FromRgb(0x0B, 0x57, 0xD0)),
            "PillOrangeBgBrush" => new SolidColorBrush(Color.FromRgb(0xFE, 0xF3, 0xE2)),
            "PillOrangeFgBrush" => new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)),
            "PillGreyBgBrush" => new SolidColorBrush(Color.FromRgb(0xEE, 0xF1, 0xF5)),
            "PillGreyFgBrush" => new SolidColorBrush(Color.FromRgb(0x5F, 0x63, 0x68)),
            "PillRedBgBrush" => new SolidColorBrush(Color.FromRgb(0xFD, 0xEC, 0xEC)),
            "PillRedFgBrush" => new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E)),
            "PillPurpleBgBrush" => new SolidColorBrush(Color.FromRgb(0xF1, 0xEA, 0xFE)),
            "PillPurpleFgBrush" => new SolidColorBrush(Color.FromRgb(0x6D, 0x28, 0xD9)),
            _ => new SolidColorBrush(Colors.Transparent)
        };
    }
}
