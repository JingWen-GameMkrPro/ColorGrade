using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ColorGrade.App.Services;

public sealed record ThemeTonePreset(
    string Id,
    string Name,
    string BgTopLeftHex,
    string BgMidHex,
    string BgBottomRightHex,
    string PanelHex,
    string CardTopHex,
    string CardBottomHex);

public sealed record ButtonAccentPreset(
    string Id,
    string Name,
    string StartHex,
    string MidHex,
    string EndHex);

public static class ThemeManager
{
    public const string CustomId = "custom";

    public static IReadOnlyList<ThemeTonePreset> TonePresets { get; } = new[]
    {
        new ThemeTonePreset("obsidian", "深邃藍黑", "#080A10", "#0C1120", "#090C16", "#D8121622", "#DF1E253B", "#D4151B2C"),
        new ThemeTonePreset("carbon",   "純粹曜石", "#0A0A0C", "#111216", "#0B0C0F", "#D816171C", "#DF22242B", "#D4181A20"),
        new ThemeTonePreset("nebula",   "極光深紫", "#0D0914", "#150E24", "#0C0916", "#D8181228", "#DF281D3E", "#D41A132B"),
        new ThemeTonePreset("emerald",  "森林墨綠", "#07100E", "#0B1916", "#081210", "#D80F1E1B", "#DF18302B", "#D411221E"),
        new ThemeTonePreset("slate",    "暖岩灰褐", "#12100E", "#1A1714", "#100E0C", "#D81F1C18", "#DF2E2924", "#D4211D19")
    };

    public static IReadOnlyList<ButtonAccentPreset> AccentPresets { get; } = new[]
    {
        new ButtonAccentPreset("aurora",  "極光青紫", "#38BDF8", "#6366F1", "#8B5CF6"),
        new ButtonAccentPreset("rose",    "霓虹洋紅", "#FB7185", "#EC4899", "#A855F7"),
        new ButtonAccentPreset("emerald", "翡翠青綠", "#2DD4BF", "#10B981", "#0EA5E9"),
        new ButtonAccentPreset("amber",   "琥珀鎏金", "#FBBF24", "#F59E0B", "#EF4444"),
        new ButtonAccentPreset("sky",     "冰晶天藍", "#7DD3FC", "#38BDF8", "#3B82F6")
    };

    public static void ApplyTheme(AppSettings settings)
    {
        if (Application.Current is null) return;
        var res = Application.Current.Resources;

        // 1. Resolve Base Theme Tone
        Color bgTopLeft, bgMid, bgBottomRight, panelColor, cardTop, cardBottom;
        if (settings.ThemeToneId == CustomId && TryParseHexColor(settings.CustomBaseHex, out var baseCol))
        {
            bgTopLeft = ScaleBrightness(baseCol, 0.72);
            bgMid = baseCol;
            bgBottomRight = ScaleBrightness(baseCol, 0.85);
            panelColor = WithAlpha(ScaleBrightness(baseCol, 1.32), 0xD8);
            cardTop = WithAlpha(ScaleBrightness(baseCol, 1.85), 0xDF);
            cardBottom = WithAlpha(ScaleBrightness(baseCol, 1.42), 0xD4);
        }
        else
        {
            var tone = TonePresets.FirstOrDefault(p => p.Id == settings.ThemeToneId) ?? TonePresets[0];
            bgTopLeft = ParseOrDefault(tone.BgTopLeftHex, Color.FromRgb(0x08, 0x0A, 0x10));
            bgMid = ParseOrDefault(tone.BgMidHex, Color.FromRgb(0x0C, 0x11, 0x20));
            bgBottomRight = ParseOrDefault(tone.BgBottomRightHex, Color.FromRgb(0x09, 0x0C, 0x16));
            panelColor = ParseOrDefault(tone.PanelHex, Color.FromArgb(0xD8, 0x12, 0x16, 0x22));
            cardTop = ParseOrDefault(tone.CardTopHex, Color.FromArgb(0xDF, 0x1E, 0x25, 0x3B));
            cardBottom = ParseOrDefault(tone.CardBottomHex, Color.FromArgb(0xD4, 0x15, 0x1B, 0x2C));
        }

        // 2. Resolve Button & Accent Colors
        Color accentStart, accentMid, accentEnd;
        if (settings.ButtonAccentId == CustomId)
        {
            accentStart = ParseOrDefault(settings.CustomButtonStartHex, Color.FromRgb(0x38, 0xBD, 0xF8));
            accentEnd = ParseOrDefault(settings.CustomButtonEndHex, Color.FromRgb(0x8B, 0x5C, 0xF6));
            accentMid = Blend(accentStart, accentEnd, 0.5);
        }
        else
        {
            var accent = AccentPresets.FirstOrDefault(p => p.Id == settings.ButtonAccentId) ?? AccentPresets[0];
            accentStart = ParseOrDefault(accent.StartHex, Color.FromRgb(0x38, 0xBD, 0xF8));
            accentMid = ParseOrDefault(accent.MidHex, Color.FromRgb(0x63, 0x66, 0xF1));
            accentEnd = ParseOrDefault(accent.EndHex, Color.FromRgb(0x8B, 0x5C, 0xF6));
        }

        // Replace full Brush / Effect objects so DynamicResource listeners update instantaneously.
        var windowBg = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(bgTopLeft, 0.0),
                new GradientStop(bgMid, 0.52),
                new GradientStop(bgBottomRight, 1.0)
            }
        };
        windowBg.Freeze();
        res["WindowBackgroundBrush"] = windowBg;

        var glowTopLeft = new RadialGradientBrush
        {
            Center = new Point(0.1, 0.0),
            RadiusX = 0.65,
            RadiusY = 0.55,
            GradientStops =
            {
                new GradientStop(WithAlpha(accentStart, 0x22), 0.0),
                new GradientStop(WithAlpha(bgTopLeft, 0x00), 1.0)
            }
        };
        glowTopLeft.Freeze();
        res["AmbientGlowTopLeft"] = glowTopLeft;

        var glowBottomRight = new RadialGradientBrush
        {
            Center = new Point(0.92, 0.95),
            RadiusX = 0.55,
            RadiusY = 0.55,
            GradientStops =
            {
                new GradientStop(WithAlpha(accentEnd, 0x22), 0.0),
                new GradientStop(WithAlpha(bgTopLeft, 0x00), 1.0)
            }
        };
        glowBottomRight.Freeze();
        res["AmbientGlowBottomRight"] = glowBottomRight;

        res["BgObsidianBrush"] = FreezeBrush(bgTopLeft);
        res["GlassPanelBrush"] = FreezeBrush(panelColor);
        res["GlassPanelElevatedBrush"] = FreezeBrush(WithAlpha(ScaleBrightness(panelColor, 1.18), 0xE6));
        res["GlassCardBrush"] = FreezeBrush(cardTop);
        res["GlassCardHoverBrush"] = FreezeBrush(WithAlpha(ScaleBrightness(cardTop, 1.18), 0xE0));

        var cardSurface = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(cardTop, 0.0),
                new GradientStop(cardBottom, 1.0)
            }
        };
        cardSurface.Freeze();
        res["CardSurfaceBrush"] = cardSurface;

        var primaryGrad = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(accentStart, 0.0),
                new GradientStop(accentMid, 0.55),
                new GradientStop(accentEnd, 1.0)
            }
        };
        primaryGrad.Freeze();
        res["PrimaryGradientBrush"] = primaryGrad;

        var primaryHover = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(Blend(accentStart, Colors.White, 0.22), 0.0),
                new GradientStop(Blend(accentMid, Colors.White, 0.22), 0.55),
                new GradientStop(Blend(accentEnd, Colors.White, 0.22), 1.0)
            }
        };
        primaryHover.Freeze();
        res["PrimaryGradientHoverBrush"] = primaryHover;

        var sliderFill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            GradientStops =
            {
                new GradientStop(accentStart, 0.0),
                new GradientStop(accentMid, 1.0)
            }
        };
        sliderFill.Freeze();
        res["SliderActiveFillBrush"] = sliderFill;

        res["AccentCyanBrush"] = FreezeBrush(accentStart);
        res["AccentVioletBrush"] = FreezeBrush(accentEnd);

        var glowEffect = new DropShadowEffect
        {
            Color = accentStart,
            BlurRadius = 16,
            ShadowDepth = 0,
            Opacity = 0.38
        };
        glowEffect.Freeze();
        res["AccentGlow"] = glowEffect;
    }

    public static bool TryParseHexColor(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;

        var clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 &&
            byte.TryParse(clean.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
            byte.TryParse(clean.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
            byte.TryParse(clean.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            color = Color.FromRgb(r, g, b);
            return true;
        }

        if (clean.Length == 8 &&
            byte.TryParse(clean.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a) &&
            byte.TryParse(clean.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r8) &&
            byte.TryParse(clean.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g8) &&
            byte.TryParse(clean.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b8))
        {
            color = Color.FromArgb(a, r8, g8, b8);
            return true;
        }

        return false;
    }

    public static string ColorToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Color ParseOrDefault(string hex, Color fallback) =>
        TryParseHexColor(hex, out var c) ? c : fallback;

    private static SolidColorBrush FreezeBrush(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    private static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static Color ScaleBrightness(Color c, double factor)
    {
        byte r = (byte)Math.Clamp(Math.Round(c.R * factor), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round(c.G * factor), 0, 255);
        byte b = (byte)Math.Clamp(Math.Round(c.B * factor), 0, 255);
        return Color.FromArgb(c.A, r, g, b);
    }

    private static Color Blend(Color a, Color b, double t)
    {
        byte r = (byte)Math.Clamp(Math.Round(a.R + (b.R - a.R) * t), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round(a.G + (b.G - a.G) * t), 0, 255);
        byte bl = (byte)Math.Clamp(Math.Round(a.B + (b.B - a.B) * t), 0, 255);
        return Color.FromRgb(r, g, bl);
    }
}
