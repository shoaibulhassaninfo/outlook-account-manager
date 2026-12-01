using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OutlookAccountManager.Services;

// v0.42 — real official brand logos for the Detected Browsers list.
// The 7 kinds with official logo assets (128px PNGs, normalized from
// the genuine brand marks — Wikimedia Commons official files) map to
// pack URIs; Built-in maps to the 3D Orbit O app icon. Every other
// detected kind (Opera GX, Arc, ...) has no logo asset and keeps the
// globe fallback Path in the template.
// Logos are plain image assets — NO theme brush is ever applied to
// them, so they render in their original brand colours in every
// Appearance theme (Shoaib's rule, 2026-12-01).
// Not-detected rows render the same logo in grayscale: the conversion
// preserves the alpha channel (FormatConvertedBitmap to Gray8 would
// drop transparency, so the pixels are converted by hand with a
// WriteableBitmap) and is cached per kind. The fade itself lives in
// the XAML template (Opacity 0.38, HTML .off) — the service only
// grayscales, so the two never stack into a double-fade.
public static class BrowserLogoService
{
    private static readonly Dictionary<string, string> LogoUris = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Chrome"] = "pack://application:,,,/Assets/BrowserLogos/chrome.png",
        ["Firefox"] = "pack://application:,,,/Assets/BrowserLogos/firefox.png",
        ["Edge"] = "pack://application:,,,/Assets/BrowserLogos/edge.png",
        ["Opera"] = "pack://application:,,,/Assets/BrowserLogos/opera.png",
        ["Brave"] = "pack://application:,,,/Assets/BrowserLogos/brave.png",
        ["Vivaldi"] = "pack://application:,,,/Assets/BrowserLogos/vivaldi.png",
        ["DuckDuckGo"] = "pack://application:,,,/Assets/BrowserLogos/duckduckgo.png",
        ["BuiltIn"] = "pack://application:,,,/Assets/app.ico",
    };

    // The 7 logo kinds, in the canonical display order (Firefox first,
    // then Edge, Chrome — the creation order from Shoaib's own test).
    public static readonly string[] LogoKinds =
        { "Firefox", "Edge", "Chrome", "Brave", "Opera", "Vivaldi", "DuckDuckGo" };

    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static bool HasLogo(string? kind) => kind != null && LogoUris.ContainsKey(kind);

    public static ImageSource? GetLogo(string? kind, bool detected = true)
    {
        if (kind == null || !LogoUris.TryGetValue(kind, out var uri)) return null;
        var key = kind + (detected ? "" : ":grey");
        if (Cache.TryGetValue(key, out var cached)) return cached;
        try
        {
            var bmp = new BitmapImage(new Uri(uri, UriKind.Absolute));
            ImageSource result = detected ? bmp : ToGrayscale(bmp);
            if (result.CanFreeze) result.Freeze();
            Cache[key] = result;
            return result;
        }
        catch { return null; }
    }

    // Grayscale only — alpha is preserved exactly, so the template's
    // 0.38 fade is the only opacity change on not-detected rows.
    private static ImageSource ToGrayscale(BitmapImage source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var wb = new WriteableBitmap(converted);
        var w = wb.PixelWidth; var h = wb.PixelHeight;
        var stride = w * 4;
        var pixels = new byte[h * stride];
        wb.CopyPixels(pixels, stride, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var b = pixels[i]; var g = pixels[i + 1]; var r = pixels[i + 2];
            var grey = (byte)(0.299 * r + 0.587 * g + 0.114 * b);
            pixels[i] = grey; pixels[i + 1] = grey; pixels[i + 2] = grey;
        }
        var greyBmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        greyBmp.WritePixels(new Int32Rect(0, 0, w, h), pixels, stride, 0);
        return greyBmp;
    }
}
