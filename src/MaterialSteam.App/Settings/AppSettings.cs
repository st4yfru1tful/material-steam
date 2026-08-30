using MaterialSteam.App.Theming;

namespace MaterialSteam.App.Settings;

public enum LibraryLayout { Grid, CompactGrid, List }

public sealed record AppSettings
{
    public bool FirstRunComplete { get; init; }
    public ThemeMode ThemeMode { get; init; } = ThemeMode.System;
    public ThemeSeedSource SeedSource { get; init; } = ThemeSeedSource.WindowsAccent;
    public string CustomSeed { get; init; } = "#6750A4";
    public bool ReducedMotion { get; init; }
    public LibraryLayout LibraryLayout { get; init; } = LibraryLayout.Grid;
    public bool ShowUnavailableGames { get; init; } = true;
    public bool ArtworkColorOnDetails { get; init; } = true;
    public bool CloseToTray { get; init; }
    public bool LaunchAtStartup { get; init; }
    public string StartPage { get; init; } = "Home";

    public ThemePreferences ToThemePreferences() => new(ThemeMode, SeedSource, CustomSeed, ReducedMotion);
}
