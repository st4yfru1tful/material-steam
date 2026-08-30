using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using Color = System.Windows.Media.Color;
using WpfApplication = System.Windows.Application;

namespace MaterialSteam.App.Theming;

public enum ThemeMode { System, Light, Dark }
public enum ThemeSeedSource { WindowsAccent, Custom, Artwork }

public sealed record ThemePreferences(
    ThemeMode Mode = ThemeMode.System,
    ThemeSeedSource SeedSource = ThemeSeedSource.WindowsAccent,
    string CustomSeed = "#6750A4",
    bool ReducedMotion = false);

public sealed record MaterialColorScheme(
    Color Primary, Color OnPrimary, Color PrimaryContainer, Color OnPrimaryContainer,
    Color Secondary, Color OnSecondary, Color SecondaryContainer, Color OnSecondaryContainer,
    Color Tertiary, Color TertiaryContainer, Color OnTertiaryContainer,
    Color Surface, Color SurfaceDim, Color SurfaceContainerLowest, Color SurfaceContainerLow,
    Color SurfaceContainer, Color SurfaceContainerHigh, Color SurfaceContainerHighest,
    Color OnSurface, Color OnSurfaceVariant, Color Outline, Color OutlineVariant,
    Color Error, Color OnError, Color Success, Color Scrim)
{
    public IReadOnlyDictionary<string, Color> ToResourceMap() => new Dictionary<string, Color>
    {
        ["PrimaryBrush"] = Primary,
        ["OnPrimaryBrush"] = OnPrimary,
        ["PrimaryContainerBrush"] = PrimaryContainer,
        ["OnPrimaryContainerBrush"] = OnPrimaryContainer,
        ["SecondaryBrush"] = Secondary,
        ["OnSecondaryBrush"] = OnSecondary,
        ["SecondaryContainerBrush"] = SecondaryContainer,
        ["OnSecondaryContainerBrush"] = OnSecondaryContainer,
        ["TertiaryBrush"] = Tertiary,
        ["TertiaryContainerBrush"] = TertiaryContainer,
        ["OnTertiaryContainerBrush"] = OnTertiaryContainer,
        ["SurfaceBrush"] = Surface,
        ["SurfaceDimBrush"] = SurfaceDim,
        ["SurfaceContainerLowestBrush"] = SurfaceContainerLowest,
        ["SurfaceContainerLowBrush"] = SurfaceContainerLow,
        ["SurfaceContainerBrush"] = SurfaceContainer,
        ["SurfaceContainerHighBrush"] = SurfaceContainerHigh,
        ["SurfaceContainerHighestBrush"] = SurfaceContainerHighest,
        ["OnSurfaceBrush"] = OnSurface,
        ["OnSurfaceVariantBrush"] = OnSurfaceVariant,
        ["OutlineBrush"] = Outline,
        ["OutlineVariantBrush"] = OutlineVariant,
        ["ErrorBrush"] = Error,
        ["OnErrorBrush"] = OnError,
        ["SuccessBrush"] = Success,
        ["ScrimBrush"] = Scrim
    };
}

public sealed class ThemeService
{
    private ThemePreferences _preferences = new();

    public ThemePreferences Preferences => _preferences;
    public MaterialColorScheme CurrentScheme { get; private set; } = CreateScheme(Color.FromRgb(103, 80, 164), true);
    public bool IsDark { get; private set; } = true;
    public event EventHandler? ThemeChanged;

    public void Apply(ThemePreferences preferences, Color? artworkSeed = null, bool animate = true)
    {
        _preferences = preferences;
        IsDark = preferences.Mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => IsWindowsDarkMode()
        };

        var seed = preferences.SeedSource switch
        {
            ThemeSeedSource.Custom when TryParseColor(preferences.CustomSeed, out var custom) => custom,
            ThemeSeedSource.Artwork when artworkSeed is not null => artworkSeed.Value,
            _ => GetWindowsAccentColor()
        };

        CurrentScheme = CreateScheme(seed, IsDark);
        ApplyResources(CurrentScheme, animate && !preferences.ReducedMotion && !SystemParameters.HighContrast);
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void ApplyResources(MaterialColorScheme scheme, bool animate)
    {
        var resources = WpfApplication.Current?.Resources;
        if (resources is null) return;

        foreach (var (key, target) in scheme.ToResourceMap())
        {
            if (resources[key] is not SolidColorBrush brush) continue;
            if (brush.IsFrozen)
            {
                // Brushes loaded from compiled resource dictionaries are commonly
                // frozen by WPF. Start the animation before publishing the
                // replacement so the resource cannot be frozen again.
                var replacement = new SolidColorBrush(target);
                if (animate)
                {
                    replacement.BeginAnimation(
                        SolidColorBrush.ColorProperty,
                        CreateColorAnimation(brush.Color, target),
                        HandoffBehavior.SnapshotAndReplace);
                }

                resources[key] = replacement;
                continue;
            }

            var current = brush.Color;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            if (!animate)
            {
                brush.Color = target;
                continue;
            }

            // The target is the base value; FillBehavior.Stop then settles on it
            // cleanly after the transition rather than retaining an animation.
            brush.Color = target;
            brush.BeginAnimation(
                SolidColorBrush.ColorProperty,
                CreateColorAnimation(current, target),
                HandoffBehavior.SnapshotAndReplace);
        }
    }

    private static ColorAnimation CreateColorAnimation(Color from, Color to) => new(from, to, TimeSpan.FromMilliseconds(210))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop
    };

    public static MaterialColorScheme CreateScheme(Color seed, bool dark)
    {
        var (_, chroma, hue) = Oklch.FromColor(seed);
        chroma = Math.Clamp(chroma, 0.075, 0.19);
        var neutralHue = hue;
        var secondaryChroma = Math.Clamp(chroma * 0.38, 0.035, 0.075);
        var tertiaryHue = (hue + 62d) % 360d;
        var tertiaryChroma = Math.Clamp(chroma * 0.72, 0.07, 0.14);

        Color Tone(double lightness, double c = -1, double? h = null) =>
            Oklch.ToColor(lightness, c < 0 ? chroma : c, h ?? hue);
        Color Neutral(double lightness, double c = 0.012) => Oklch.ToColor(lightness, c, neutralHue);
        Color SecondaryTone(double lightness) => Oklch.ToColor(lightness, secondaryChroma, hue);
        Color TertiaryTone(double lightness) => Oklch.ToColor(lightness, tertiaryChroma, tertiaryHue);
        Color ErrorTone(double lightness) => Oklch.ToColor(lightness, 0.19, 28);
        Color SuccessTone(double lightness) => Oklch.ToColor(lightness, 0.13, 148);

        return dark
            ? new MaterialColorScheme(
                Tone(.82), Tone(.22), Tone(.33), Tone(.92),
                SecondaryTone(.82), SecondaryTone(.22), SecondaryTone(.32), SecondaryTone(.91),
                TertiaryTone(.82), TertiaryTone(.33), TertiaryTone(.92),
                Neutral(.085), Neutral(.075), Neutral(.055), Neutral(.105), Neutral(.13), Neutral(.17), Neutral(.21),
                Neutral(.92), Neutral(.78, .025), Neutral(.60, .025), Neutral(.31, .025),
                ErrorTone(.82), ErrorTone(.22), SuccessTone(.80), Color.FromArgb(190, 0, 0, 0))
            : new MaterialColorScheme(
                Tone(.43), Tone(.99), Tone(.91), Tone(.20),
                SecondaryTone(.43), SecondaryTone(.99), SecondaryTone(.90), SecondaryTone(.20),
                TertiaryTone(.43), TertiaryTone(.90), TertiaryTone(.20),
                Neutral(.985), Neutral(.87), Neutral(1.0), Neutral(.965), Neutral(.945), Neutral(.915), Neutral(.885),
                Neutral(.20), Neutral(.40, .025), Neutral(.52, .025), Neutral(.80, .025),
                ErrorTone(.43), ErrorTone(.99), SuccessTone(.40), Color.FromArgb(165, 0, 0, 0));
    }

    public static Color GetWindowsAccentColor()
    {
        try
        {
            if (DwmGetColorizationColor(out var raw, out _) == 0)
                return Color.FromRgb((byte)(raw >> 16), (byte)(raw >> 8), (byte)raw);
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("ColorizationColor") is int value)
                return Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        }
        catch (Exception) { }
        return Color.FromRgb(103, 80, 164);
    }

    public static bool IsWindowsDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int value || value == 0;
        }
        catch (Exception) { return true; }
    }

    public static bool TryParseColor(string text, out Color color)
    {
        try
        {
            var value = System.Windows.Media.ColorConverter.ConvertFromString(text);
            if (value is Color parsed) { color = parsed; return true; }
        }
        catch (FormatException) { }
        catch (NotSupportedException) { }
        color = Color.FromRgb(103, 80, 164);
        return false;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetColorizationColor(out uint colorizationColor, [MarshalAs(UnmanagedType.Bool)] out bool opaqueBlend);

    private static class Oklch
    {
        public static (double L, double C, double H) FromColor(Color color)
        {
            static double Linear(byte c)
            {
                var v = c / 255d;
                return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
            }
            var r = Linear(color.R); var g = Linear(color.G); var b = Linear(color.B);
            var l = Math.Cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b);
            var m = Math.Cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b);
            var s = Math.Cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
            var labL = .2104542553 * l + .793617785 * m - .0040720468 * s;
            var a = 1.9779984951 * l - 2.428592205 * m + .4505937099 * s;
            var bb = .0259040371 * l + .7827717662 * m - .808675766 * s;
            var c = Math.Sqrt(a * a + bb * bb);
            var h = Math.Atan2(bb, a) * 180 / Math.PI;
            return (labL, c, h < 0 ? h + 360 : h);
        }

        public static Color ToColor(double lightness, double chroma, double hue)
        {
            for (var attempt = 0; attempt < 18; attempt++)
            {
                var radians = hue * Math.PI / 180;
                var a = chroma * Math.Cos(radians); var b = chroma * Math.Sin(radians);
                var l = lightness + .3963377774 * a + .2158037573 * b;
                var m = lightness - .1055613458 * a - .0638541728 * b;
                var s = lightness - .0894841775 * a - 1.291485548 * b;
                l = l * l * l; m = m * m * m; s = s * s * s;
                var r = 4.0767416621 * l - 3.3077115913 * m + .2309699292 * s;
                var g = -.2684380046 * l + 2.6097574011 * m - .3413193965 * s;
                var blue = -.0041960863 * l - .7034186147 * m + 1.707614701 * s;
                if (r is >= 0 and <= 1 && g is >= 0 and <= 1 && blue is >= 0 and <= 1)
                    return Color.FromRgb(ToByte(r), ToByte(g), ToByte(blue));
                chroma *= .88;
            }
            return Color.FromRgb(ToByte(lightness), ToByte(lightness), ToByte(lightness));
        }

        private static byte ToByte(double linear)
        {
            var value = linear <= .0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - .055;
            return (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
        }
    }
}
