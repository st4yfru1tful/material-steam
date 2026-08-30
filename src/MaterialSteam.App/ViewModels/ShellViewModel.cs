using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using MaterialSteam.App.Artwork;
using MaterialSteam.App.Infrastructure;
using MaterialSteam.App.Lifecycle;
using MaterialSteam.App.Settings;
using MaterialSteam.App.Theming;
using MaterialSteam.Core;
using MaterialSteam.Models;
using MaterialSteam.Services.Metadata;
using MaterialSteam.Services.Paths;
using MaterialSteam.Services.Settings;
using MaterialSteam.Services.Storage;
using Microsoft.Extensions.Logging;
using WpfApplication = System.Windows.Application;

namespace MaterialSteam.App.ViewModels;

public sealed class ShellViewModel : ObservableObject, IDisposable
{
    private readonly ISteamInstallationService _installationService;
    private readonly ISteamLibraryService _libraryService;
    private readonly ISteamAccountService _accountService;
    private readonly ISteamScreenshotService _screenshotService;
    private readonly ISteamRunningStateService _runningStateService;
    private readonly ISteamLauncherService _launcherService;
    private readonly ISteamLibraryWatcher _watcher;
    private readonly FavoritesRepository _favorites;
    private readonly GameCacheRepository _gameCache;
    private readonly MaterialSteamDatabase _database;
    private readonly ISteamStoreMetadataProvider _metadataProvider;
    private readonly GameArtworkService _artwork;
    private readonly JsonSettingsStore<AppSettings> _settingsStore;
    private readonly ThemeService _theme;
    private readonly AppDataPaths _paths;
    private readonly IStartupRegistrationService _startup;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly Stack<NavigationEntry> _backStack = new();
    private readonly Stack<NavigationEntry> _forwardStack = new();
    private CancellationTokenSource? _snackbarCancellation;
    private SteamInstallation? _steamInstallation;
    private SteamLibraryCatalog? _catalog;
    private object _currentPage;
    private AppSection _currentSection = AppSection.Home;
    private GameItemViewModel? _selectedGame;
    private GameItemViewModel? _featuredGame;
    private bool _isLoading = true;
    private bool _isSteamRunning;
    private bool _isOffline;
    private bool _isCommandPaletteOpen;
    private string _commandQuery = string.Empty;
    private string _librarySearchText = string.Empty;
    private bool _installedOnly;
    private bool _favoritesOnly;
    private bool _updatesOnly;
    private string _librarySort = "Name";
    private string? _snackbarMessage;
    private string? _errorMessage;
    private int _onboardingStep;
    private AppSettings _settings = new();
    private bool _disposed;

    public ShellViewModel(
        ISteamInstallationService installationService,
        ISteamLibraryService libraryService,
        ISteamAccountService accountService,
        ISteamScreenshotService screenshotService,
        ISteamRunningStateService runningStateService,
        ISteamLauncherService launcherService,
        ISteamLibraryWatcher watcher,
        FavoritesRepository favorites,
        GameCacheRepository gameCache,
        MaterialSteamDatabase database,
        ISteamStoreMetadataProvider metadataProvider,
        GameArtworkService artwork,
        JsonSettingsStore<AppSettings> settingsStore,
        ThemeService theme,
        AppDataPaths paths,
        IStartupRegistrationService startup,
        ILogger<ShellViewModel> logger)
    {
        _installationService = installationService; _libraryService = libraryService; _accountService = accountService;
        _screenshotService = screenshotService; _runningStateService = runningStateService; _launcherService = launcherService;
        _watcher = watcher; _favorites = favorites; _gameCache = gameCache; _database = database;
        _metadataProvider = metadataProvider; _artwork = artwork; _settingsStore = settingsStore; _theme = theme;
        _paths = paths; _startup = startup; _logger = logger;

        _currentPage = new HomePageViewModel(this);
        LibraryGames = CollectionViewSource.GetDefaultView(Games);
        LibraryGames.Filter = FilterGame;

        NavigateCommand = new RelayCommand<string>(key => Navigate(ParseSection(key)));
        OpenGameCommand = new RelayCommand<GameItemViewModel>(game => { if (game is not null) Navigate(AppSection.GameDetails, game); });
        PlayGameCommand = new AsyncRelayCommand<GameItemViewModel>(PlayAsync, game => game is not null && game.IsAvailable);
        ToggleFavoriteCommand = new AsyncRelayCommand<GameItemViewModel>(ToggleFavoriteAsync, game => game is not null);
        BrowseFilesCommand = new AsyncRelayCommand<GameItemViewModel>(BrowseFilesAsync, game => game is not null && game.IsAvailable);
        OpenStoreCommand = new AsyncRelayCommand<GameItemViewModel>(OpenStoreAsync, game => game is not null);
        OpenCommunityCommand = new AsyncRelayCommand<GameItemViewModel>(OpenCommunityAsync, game => game is not null);
        OpenWorkshopCommand = new AsyncRelayCommand<GameItemViewModel>(OpenWorkshopAsync, game => game is not null);
        OpenScreenshotFolderCommand = new RelayCommand<ScreenshotItemViewModel>(OpenScreenshotFolder);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        BackCommand = new RelayCommand(GoBack, () => _backStack.Count > 0);
        ForwardCommand = new RelayCommand(GoForward, () => _forwardStack.Count > 0);
        OpenCommandPaletteCommand = new RelayCommand(() => IsCommandPaletteOpen = true);
        CloseCommandPaletteCommand = new RelayCommand(() => IsCommandPaletteOpen = false);
        SetThemeModeCommand = new RelayCommand<string>(SetThemeMode);
        SetSeedSourceCommand = new RelayCommand<string>(SetSeedSource);
        SetCustomSeedCommand = new RelayCommand<string>(SetCustomSeed);
        SetLayoutCommand = new RelayCommand<string>(SetLayout);
        AdvanceOnboardingCommand = new RelayCommand(AdvanceOnboarding);
        PreviousOnboardingCommand = new RelayCommand(() => OnboardingStep = Math.Max(0, OnboardingStep - 1));
        OpenOfficialFeatureCommand = new RelayCommand<string>(OpenOfficialFeature);
        OpenLogsCommand = new RelayCommand(OpenLogs);
        ClearArtworkCacheCommand = new RelayCommand(ClearArtworkCache);
        DismissSnackbarCommand = new RelayCommand(() => SnackbarMessage = null);

        _watcher.Changed += WatcherOnChanged;
        NetworkChange.NetworkAvailabilityChanged += NetworkAvailabilityChanged;
    }

    public ObservableCollection<GameItemViewModel> Games { get; } = [];
    public ObservableCollection<SteamLibraryFolder> Libraries { get; } = [];
    public ObservableCollection<SteamAccount> Accounts { get; } = [];
    public ObservableCollection<ScreenshotItemViewModel> Screenshots { get; } = [];
    public ObservableCollection<PaletteActionViewModel> CommandResults { get; } = [];
    public ICollectionView LibraryGames { get; }
    public IReadOnlyList<string> SortOptions { get; } = ["Name", "Recently updated", "Size", "Status"];

    public ICommand NavigateCommand { get; }
    public ICommand OpenGameCommand { get; }
    public ICommand PlayGameCommand { get; }
    public ICommand ToggleFavoriteCommand { get; }
    public ICommand BrowseFilesCommand { get; }
    public ICommand OpenStoreCommand { get; }
    public ICommand OpenCommunityCommand { get; }
    public ICommand OpenWorkshopCommand { get; }
    public ICommand OpenScreenshotFolderCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand BackCommand { get; }
    public ICommand ForwardCommand { get; }
    public ICommand OpenCommandPaletteCommand { get; }
    public ICommand CloseCommandPaletteCommand { get; }
    public ICommand SetThemeModeCommand { get; }
    public ICommand SetSeedSourceCommand { get; }
    public ICommand SetCustomSeedCommand { get; }
    public ICommand SetLayoutCommand { get; }
    public ICommand AdvanceOnboardingCommand { get; }
    public ICommand PreviousOnboardingCommand { get; }
    public ICommand OpenOfficialFeatureCommand { get; }
    public ICommand OpenLogsCommand { get; }
    public ICommand ClearArtworkCacheCommand { get; }
    public ICommand DismissSnackbarCommand { get; }

    public object CurrentPage { get => _currentPage; private set => SetProperty(ref _currentPage, value); }
    public AppSection CurrentSection { get => _currentSection; private set { if (SetProperty(ref _currentSection, value)) OnPropertyChanged(nameof(SelectedNavigationKey)); } }
    public string SelectedNavigationKey => CurrentSection == AppSection.GameDetails ? nameof(AppSection.Library) : CurrentSection.ToString();
    public GameItemViewModel? SelectedGame { get => _selectedGame; private set => SetProperty(ref _selectedGame, value); }
    public GameItemViewModel? FeaturedGame { get => _featuredGame; private set => SetProperty(ref _featuredGame, value); }
    public SteamInstallation? SteamInstallation { get => _steamInstallation; private set { if (SetProperty(ref _steamInstallation, value)) OnPropertyChanged(nameof(SteamDirectoryText)); } }
    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }
    public bool IsSteamRunning { get => _isSteamRunning; private set { if (SetProperty(ref _isSteamRunning, value)) OnPropertyChanged(nameof(SteamStatusText)); } }
    public bool IsOffline { get => _isOffline; private set { if (SetProperty(ref _isOffline, value)) OnPropertyChanged(nameof(ConnectionStatusText)); } }
    public bool IsCommandPaletteOpen { get => _isCommandPaletteOpen; set { if (SetProperty(ref _isCommandPaletteOpen, value) && value) { CommandQuery = string.Empty; UpdateCommandResults(); } } }
    public string CommandQuery { get => _commandQuery; set { if (SetProperty(ref _commandQuery, value)) UpdateCommandResults(); } }
    public string LibrarySearchText { get => _librarySearchText; set { if (SetProperty(ref _librarySearchText, value)) LibraryGames.Refresh(); } }
    public bool InstalledOnly { get => _installedOnly; set { if (SetProperty(ref _installedOnly, value)) LibraryGames.Refresh(); } }
    public bool FavoritesOnly { get => _favoritesOnly; set { if (SetProperty(ref _favoritesOnly, value)) LibraryGames.Refresh(); } }
    public bool UpdatesOnly { get => _updatesOnly; set { if (SetProperty(ref _updatesOnly, value)) LibraryGames.Refresh(); } }
    public string LibrarySort { get => _librarySort; set { if (SetProperty(ref _librarySort, value)) ApplySort(); } }
    public string? SnackbarMessage { get => _snackbarMessage; private set => SetProperty(ref _snackbarMessage, value); }
    public string? ErrorMessage { get => _errorMessage; private set => SetProperty(ref _errorMessage, value); }
    public int OnboardingStep { get => _onboardingStep; private set => SetProperty(ref _onboardingStep, value); }
    public bool ShowOnboarding => !_settings.FirstRunComplete;
    public bool SteamDetected => SteamInstallation is not null;
    public string SteamStatusText => SteamInstallation is null ? "Steam not detected" : IsSteamRunning ? "Steam is running" : "Steam is ready";
    public string GreetingText => DateTime.Now.Hour switch { < 5 => "Up late?", < 12 => "Good morning.", < 17 => "Good afternoon.", < 22 => "Good evening.", _ => "Up late?" };
    public string ConnectionStatusText => IsOffline ? "Offline • local features available" : "Online";
    public string SteamDirectoryText => SteamInstallation?.InstallDirectory ?? "Not detected";
    public string LibrarySummaryText => IsLoading ? "Scanning your local Steam libraries…" : $"{Games.Count} installed • {Libraries.Count} {(Libraries.Count == 1 ? "library" : "libraries")}";
    public string ProfileName => Accounts.FirstOrDefault(account => account.IsMostRecent)?.PersonaName ?? Accounts.FirstOrDefault()?.PersonaName ?? "Local player";
    public string ProfileInitials => string.Concat(ProfileName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(word => char.ToUpperInvariant(word[0])));
    public int UpdateCount => Games.Count(game => game.RequiresUpdate || game.Manifest.IsBusy);
    public int FavoriteCount => Games.Count(game => game.IsFavorite);
    public int TotalScreenshotCount => Screenshots.Count;
    public ulong TotalLibraryBytes => (ulong)Games.Aggregate(0m, (sum, game) => sum + game.Manifest.SizeOnDiskBytes);
    public string TotalLibrarySizeText => FormatBytes(TotalLibraryBytes);
    public IReadOnlyList<GameItemViewModel> RecentGames => Games.OrderByDescending(game => game.Manifest.LastPlayedAt ?? game.Manifest.LastUpdatedAt ?? DateTimeOffset.MinValue).Take(8).ToArray();
    public IReadOnlyList<GameItemViewModel> FavoriteGames => Games.Where(game => game.IsFavorite).Take(8).ToArray();
    public IReadOnlyList<GameItemViewModel> DownloadGames => Games.Where(game => game.Manifest.IsBusy || game.RequiresUpdate).OrderByDescending(game => game.Manifest.IsBusy).ToArray();
    public MaterialSteam.App.Theming.ThemeMode ThemeMode => _settings.ThemeMode;
    public ThemeSeedSource SeedSource => _settings.SeedSource;
    public bool IsSystemTheme => ThemeMode == MaterialSteam.App.Theming.ThemeMode.System;
    public bool IsLightTheme => ThemeMode == MaterialSteam.App.Theming.ThemeMode.Light;
    public bool IsDarkTheme => ThemeMode == MaterialSteam.App.Theming.ThemeMode.Dark;
    public bool UsesWindowsAccent => SeedSource == MaterialSteam.App.Theming.ThemeSeedSource.WindowsAccent;
    public bool UsesArtworkAccent => SeedSource == MaterialSteam.App.Theming.ThemeSeedSource.Artwork;
    public bool UsesCustomAccent => SeedSource == MaterialSteam.App.Theming.ThemeSeedSource.Custom;
    public string CustomSeed => _settings.CustomSeed;
    public bool ReducedMotion { get => _settings.ReducedMotion; set { if (value == _settings.ReducedMotion) return; _settings = _settings with { ReducedMotion = value }; ApplyThemeAndSave(); OnPropertyChanged(); } }
    public bool ShowUnavailableGames { get => _settings.ShowUnavailableGames; set { if (value == _settings.ShowUnavailableGames) return; _settings = _settings with { ShowUnavailableGames = value }; LibraryGames.Refresh(); SaveSettingsSoon(); OnPropertyChanged(); } }
    public bool ArtworkColorOnDetails { get => _settings.ArtworkColorOnDetails; set { if (value == _settings.ArtworkColorOnDetails) return; _settings = _settings with { ArtworkColorOnDetails = value }; ApplyCurrentTheme(); SaveSettingsSoon(); OnPropertyChanged(); } }
    public bool CloseToTray { get => _settings.CloseToTray; set { if (value == _settings.CloseToTray) return; _settings = _settings with { CloseToTray = value }; SaveSettingsSoon(); OnPropertyChanged(); } }
    public bool LaunchAtStartup { get => _settings.LaunchAtStartup; set { if (value == _settings.LaunchAtStartup) return; try { _startup.SetEnabled(value); _settings = _settings with { LaunchAtStartup = value }; SaveSettingsSoon(); OnPropertyChanged(); } catch (Exception ex) { ShowMessage($"Startup setting could not be changed: {ex.Message}"); } } }
    public LibraryLayout LibraryLayout => _settings.LibraryLayout;
    public bool IsGridLayout => LibraryLayout == MaterialSteam.App.Settings.LibraryLayout.Grid;
    public bool IsCompactLayout => LibraryLayout == MaterialSteam.App.Settings.LibraryLayout.CompactGrid;
    public bool IsListLayout => LibraryLayout == MaterialSteam.App.Settings.LibraryLayout.List;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _paths.EnsureCreated();
        _settings = await _settingsStore.LoadAsync(cancellationToken);
        try { _settings = _settings with { LaunchAtStartup = _startup.GetStatus() == StartupRegistrationStatus.Registered }; } catch (Exception) { }
        ApplyCurrentTheme(); RaiseSettingsProperties();
        await _database.InitializeAsync(cancellationToken);
        IsOffline = !NetworkInterface.GetIsNetworkAvailable();
        await RefreshAsync(cancellationToken);
        OnPropertyChanged(nameof(ShowOnboarding));
        _logger.LogInformation("Material Steam initialization complete with {GameCount} games", Games.Count);
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (!await _refreshGate.WaitAsync(0, cancellationToken)) return;
        try
        {
            IsLoading = true; ErrorMessage = null;
            SteamInstallation = await _installationService.DetectAsync(cancellationToken);
            var running = await _runningStateService.GetStateAsync(cancellationToken); IsSteamRunning = running.IsRunning;
            if (SteamInstallation is null)
            {
                Games.Clear(); Libraries.Clear(); Screenshots.Clear(); Accounts.Clear(); _watcher.Stop();
                ErrorMessage = "Steam was not found. Install Steam normally, or choose Rescan after moving it.";
                return;
            }

            _catalog = await _libraryService.ScanAsync(SteamInstallation, cancellationToken);
            var favoriteIds = (await _favorites.GetAllAsync(cancellationToken)).ToHashSet();
            var byId = Games.ToDictionary(game => game.AppId);
            var nextGames = new List<GameItemViewModel>(_catalog.Apps.Count);
            foreach (var manifest in _catalog.Apps.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var item = byId.TryGetValue(manifest.AppId, out var existing) && existing.Manifest == manifest
                    ? existing : new GameItemViewModel(manifest, favoriteIds.Contains(manifest.AppId));
                item.IsFavorite = favoriteIds.Contains(manifest.AppId);
                var localArt = _artwork.FindLocal(SteamInstallation, manifest.AppId);
                item.SetArtwork(localArt.CoverPath, localArt.HeroPath, localArt.LogoPath);
                nextGames.Add(item);
            }
            Games.Clear(); foreach (var game in nextGames) Games.Add(game);
            Libraries.Clear(); foreach (var library in _catalog.Libraries) Libraries.Add(library);
            Accounts.Clear(); foreach (var account in await _accountService.DiscoverAccountsAsync(SteamInstallation, cancellationToken)) Accounts.Add(account);
            var gameNames = Games.ToDictionary(game => game.AppId, game => game.Name);
            Screenshots.Clear();
            foreach (var shot in (await _screenshotService.DiscoverScreenshotsAsync(SteamInstallation, cancellationToken)).OrderByDescending(shot => shot.CapturedAt).Take(500))
                Screenshots.Add(new ScreenshotItemViewModel(shot, gameNames.GetValueOrDefault(shot.AppId, $"App {shot.AppId}")));

            FeaturedGame = Games.OrderByDescending(game => game.Manifest.LastPlayedAt ?? game.Manifest.LastUpdatedAt ?? DateTimeOffset.MinValue).FirstOrDefault();
            _watcher.Start(SteamInstallation, _catalog.Libraries);
            await CacheCatalogAsync(cancellationToken);
            ApplySort(); UpdateDerivedProperties(); UpdateCommandResults();
            _ = LoadMissingArtworkAsync(nextGames, CancellationToken.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Steam library refresh failed");
            ErrorMessage = "Your last library remains available, but Steam could not be rescanned right now.";
            ShowMessage("Library refresh failed. See the log for details.");
        }
        finally { IsLoading = false; OnPropertyChanged(nameof(LibrarySummaryText)); _refreshGate.Release(); }
    }

    private async Task LoadMissingArtworkAsync(IEnumerable<GameItemViewModel> games, CancellationToken cancellationToken)
    {
        foreach (var game in games.Where(game => !game.HasCover || !game.HasHero))
        {
            try
            {
                var artwork = await _artwork.EnsureAsync(SteamInstallation, game.AppId, cancellationToken);
                await WpfApplication.Current.Dispatcher.InvokeAsync(() => game.SetArtwork(artwork.CoverPath, artwork.HeroPath, artwork.LogoPath));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
            catch (Exception exception) { _logger.LogDebug(exception, "Artwork unavailable for {AppId}", game.AppId); }
        }
    }

    private async Task CacheCatalogAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var entries = Games.Select(game => new GameCacheEntry(
            game.AppId, game.Name, game.Manifest.InstallDirectoryName, game.Manifest.LibraryPath,
            game.Manifest.SizeOnDiskBytes > long.MaxValue ? long.MaxValue : (long)game.Manifest.SizeOnDiskBytes,
            game.Manifest.LastUpdatedAt, game.Manifest.LastPlayedAt, null, game.IsInstalled, game.IsAvailable, null, now));
        await _gameCache.UpsertManyAsync(entries, cancellationToken);
    }

    private bool FilterGame(object candidate)
    {
        if (candidate is not GameItemViewModel game) return false;
        if (InstalledOnly && !game.IsInstalled) return false;
        if (FavoritesOnly && !game.IsFavorite) return false;
        if (UpdatesOnly && !game.RequiresUpdate && !game.Manifest.IsBusy) return false;
        if (!ShowUnavailableGames && !game.IsAvailable) return false;
        return string.IsNullOrWhiteSpace(LibrarySearchText) || game.Name.Contains(LibrarySearchText.Trim(), StringComparison.CurrentCultureIgnoreCase);
    }

    private void ApplySort()
    {
        if (LibraryGames is ListCollectionView view) view.CustomSort = new GameComparer(LibrarySort);
        LibraryGames.Refresh();
    }

    public void Navigate(AppSection section, GameItemViewModel? game = null, bool addHistory = true)
    {
        if (section == AppSection.GameDetails && game is null) return;
        if (addHistory) { _backStack.Push(new NavigationEntry(CurrentSection, SelectedGame?.AppId)); _forwardStack.Clear(); }
        CurrentSection = section; SelectedGame = game;
        CurrentPage = section switch
        {
            AppSection.Home => new HomePageViewModel(this),
            AppSection.Library => new LibraryPageViewModel(this),
            AppSection.Store => new StorePageViewModel(this),
            AppSection.Downloads => new DownloadsPageViewModel(this),
            AppSection.Friends => new FriendsPageViewModel(this),
            AppSection.Activity => new ActivityPageViewModel(this),
            AppSection.Screenshots => new ScreenshotsPageViewModel(this),
            AppSection.Achievements => new AchievementsPageViewModel(this),
            AppSection.Profile => new ProfilePageViewModel(this),
            AppSection.Settings => new SettingsPageViewModel(this),
            AppSection.GameDetails => new GameDetailsPageViewModel(this, game!),
            _ => new HomePageViewModel(this)
        };
        NotifyHistoryCommands(); IsCommandPaletteOpen = false;
        if (CurrentPage is GameDetailsPageViewModel details) _ = LoadGameDetailsAsync(details);
        else ApplyCurrentTheme();
    }

    private async Task LoadGameDetailsAsync(GameDetailsPageViewModel page)
    {
        try
        {
            var metadataTask = _metadataProvider.GetAsync(page.Game.AppId, allowNetwork: !IsOffline);
            if (_settings.ArtworkColorOnDetails && page.Game.HeroPath is not null)
            {
                var seed = await GameArtworkService.ExtractSeedAsync(page.Game.HeroPath);
                if (seed is not null) _theme.Apply(_settings.ToThemePreferences() with { SeedSource = ThemeSeedSource.Artwork }, seed);
            }
            var metadata = await metadataTask;
            page.SetMetadata(metadata?.Metadata);
        }
        catch (Exception exception) { _logger.LogDebug(exception, "Game details metadata unavailable"); page.SetMetadata(null); }
    }

    public void NotifyCurrentGameMetadataChanged()
    {
        if (CurrentPage is GameDetailsPageViewModel page) page.NotifyAll();
    }

    private async Task PlayAsync(GameItemViewModel? game, CancellationToken cancellationToken)
    {
        if (game is null) return;
        var result = await _launcherService.LaunchGameAsync(game.AppId, cancellationToken);
        ShowMessage(result.Succeeded ? $"Starting {game.Name} through Steam" : result.ErrorMessage ?? "Steam could not start the game.");
        IsSteamRunning = (await _runningStateService.GetStateAsync(cancellationToken)).IsRunning;
    }

    private async Task ToggleFavoriteAsync(GameItemViewModel? game, CancellationToken cancellationToken)
    {
        if (game is null) return;
        game.IsFavorite = !game.IsFavorite; await _favorites.SetFavoriteAsync(game.AppId, game.IsFavorite, cancellationToken);
        UpdateDerivedProperties(); LibraryGames.Refresh(); ShowMessage(game.IsFavorite ? $"Added {game.Name} to favorites" : $"Removed {game.Name} from favorites");
    }

    private async Task BrowseFilesAsync(GameItemViewModel? game, CancellationToken cancellationToken) => ShowActionResult(await _launcherService.OpenGameInstallationFolderAsync(game!.Manifest, cancellationToken), "Opened the installation folder");
    private async Task OpenStoreAsync(GameItemViewModel? game, CancellationToken cancellationToken) => ShowActionResult(await _launcherService.OpenStorePageAsync(game!.AppId, cancellationToken), "Opened in the official Steam store");
    private async Task OpenCommunityAsync(GameItemViewModel? game, CancellationToken cancellationToken) => ShowActionResult(await _launcherService.OpenCommunityHubAsync(game!.AppId, cancellationToken), "Opened the Steam Community hub");
    private async Task OpenWorkshopAsync(GameItemViewModel? game, CancellationToken cancellationToken) => ShowActionResult(await _launcherService.OpenWorkshopAsync(game!.AppId, cancellationToken), "Opened Steam Workshop");
    private void ShowActionResult(SteamActionResult result, string success) => ShowMessage(result.Succeeded ? success : result.ErrorMessage ?? "Steam could not complete that action.");

    private void GoBack()
    {
        if (_backStack.Count == 0) return;
        _forwardStack.Push(new NavigationEntry(CurrentSection, SelectedGame?.AppId)); NavigateEntry(_backStack.Pop());
    }
    private void GoForward()
    {
        if (_forwardStack.Count == 0) return;
        _backStack.Push(new NavigationEntry(CurrentSection, SelectedGame?.AppId)); NavigateEntry(_forwardStack.Pop());
    }
    private void NavigateEntry(NavigationEntry entry) => Navigate(entry.Section, entry.AppId is null ? null : Games.FirstOrDefault(game => game.AppId == entry.AppId), false);
    private void NotifyHistoryCommands() { ((RelayCommand)BackCommand).NotifyCanExecuteChanged(); ((RelayCommand)ForwardCommand).NotifyCanExecuteChanged(); }

    private void UpdateCommandResults()
    {
        CommandResults.Clear(); var query = CommandQuery.Trim();
        var sections = new[]
        {
            ("\uE80F", "Home", "Continue playing and recent activity", AppSection.Home), ("\uE8F1", "Library", "Browse every local game", AppSection.Library),
            ("\uE719", "Downloads", "See Steam-managed updates", AppSection.Downloads), ("\uE713", "Settings", "Appearance, library, and behavior", AppSection.Settings)
        };
        foreach (var item in sections.Where(item => query.Length == 0 || item.Item2.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            CommandResults.Add(new PaletteActionViewModel(item.Item1, item.Item2, item.Item3, NavigateCommand, item.Item4.ToString()));
        foreach (var game in Games.Where(game => query.Length == 0 || game.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).Take(query.Length == 0 ? 4 : 10))
            CommandResults.Add(new PaletteActionViewModel("\uE768", game.Name, $"{game.StatusText} • {game.SizeText}", OpenGameCommand, game));
    }

    private void SetThemeMode(string? value)
    {
        if (!Enum.TryParse<MaterialSteam.App.Theming.ThemeMode>(value, true, out var mode)) return;
        _settings = _settings with { ThemeMode = mode }; ApplyThemeAndSave(); RaiseSettingsProperties();
    }
    private void SetSeedSource(string? value)
    {
        if (!Enum.TryParse<ThemeSeedSource>(value, true, out var source)) return;
        _settings = _settings with { SeedSource = source }; ApplyThemeAndSave(); RaiseSettingsProperties();
    }
    private void SetCustomSeed(string? value)
    {
        if (value is null || !ThemeService.TryParseColor(value, out _)) return;
        _settings = _settings with { CustomSeed = value, SeedSource = ThemeSeedSource.Custom }; ApplyThemeAndSave(); RaiseSettingsProperties();
    }
    private void SetLayout(string? value)
    {
        if (!Enum.TryParse<LibraryLayout>(value, true, out var layout)) return;
        _settings = _settings with { LibraryLayout = layout }; RaiseSettingsProperties(); SaveSettingsSoon();
    }
    private void ApplyThemeAndSave() { ApplyCurrentTheme(); SaveSettingsSoon(); }
    private void ApplyCurrentTheme() => _theme.Apply(_settings.ToThemePreferences());
    private async void SaveSettingsSoon()
    {
        try { await _settingsStore.SaveAsync(_settings); }
        catch (Exception exception) { _logger.LogWarning(exception, "Settings could not be saved"); }
    }
    private void RaiseSettingsProperties()
    {
        foreach (var property in new[] { nameof(ThemeMode), nameof(SeedSource), nameof(IsSystemTheme), nameof(IsLightTheme), nameof(IsDarkTheme), nameof(UsesWindowsAccent), nameof(UsesArtworkAccent), nameof(UsesCustomAccent), nameof(CustomSeed), nameof(LibraryLayout), nameof(IsGridLayout), nameof(IsCompactLayout), nameof(IsListLayout), nameof(LaunchAtStartup) }) OnPropertyChanged(property);
    }

    private void AdvanceOnboarding()
    {
        if (OnboardingStep < 2) { OnboardingStep++; return; }
        _settings = _settings with { FirstRunComplete = true }; OnPropertyChanged(nameof(ShowOnboarding)); SaveSettingsSoon(); Navigate(AppSection.Home);
    }

    private void OpenOfficialFeature(string? feature)
    {
        var uri = feature?.ToLowerInvariant() switch
        {
            "store" => "steam://store",
            "downloads" => "steam://open/downloads",
            "friends" => "steam://open/friends",
            "activity" => "steam://url/CommunityHome",
            "profile" when Accounts.FirstOrDefault() is { } account => $"steam://url/SteamIDPage/{account.SteamId64}",
            "achievements" when SelectedGame is { } game => $"steam://url/SteamIDAchievements/{game.AppId}",
            _ => null
        };
        if (uri is null) { ShowMessage("That Steam destination is not available yet."); return; }
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); ShowMessage("Handed off securely to Steam"); }
        catch (Exception exception) { _logger.LogWarning(exception, "Official Steam destination failed"); ShowMessage("Steam could not open that destination."); }
    }

    private void OpenScreenshotFolder(ScreenshotItemViewModel? screenshot)
    {
        if (screenshot is null) { ShowMessage("That screenshot folder is unavailable."); return; }
        var imagePath = screenshot.ImagePath;
        if (!Directory.Exists(screenshot.FolderPath)) { ShowMessage("That screenshot folder is unavailable."); return; }
        try { _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{imagePath}\"") { UseShellExecute = true }); }
        catch (Exception exception) { _logger.LogWarning(exception, "Screenshot folder failed to open"); ShowMessage("The screenshot folder could not be opened."); }
    }
    private void OpenLogs()
    {
        try { Directory.CreateDirectory(_paths.LogsDirectory); Process.Start(new ProcessStartInfo(_paths.LogsDirectory) { UseShellExecute = true }); }
        catch (Exception exception) { _logger.LogWarning(exception, "Log folder failed to open"); }
    }
    private void ClearArtworkCache()
    {
        try
        {
            if (Directory.Exists(_paths.ArtworkCacheDirectory))
                foreach (var file in Directory.EnumerateFiles(_paths.ArtworkCacheDirectory, "*", SearchOption.AllDirectories)) File.Delete(file);
            ShowMessage("Material Steam artwork cache cleared. Local Steam artwork was untouched.");
        }
        catch (Exception exception) { _logger.LogWarning(exception, "Artwork cache clear failed"); ShowMessage("Some cached artwork is currently in use."); }
    }

    private void ShowMessage(string message)
    {
        _snackbarCancellation?.Cancel(); _snackbarCancellation?.Dispose();
        SnackbarMessage = message; _snackbarCancellation = new CancellationTokenSource(); var token = _snackbarCancellation.Token;
        _ = Task.Run(async () => { try { await Task.Delay(TimeSpan.FromSeconds(4), token); await WpfApplication.Current.Dispatcher.InvokeAsync(() => SnackbarMessage = null); } catch (OperationCanceledException) { } }, token);
    }

    private void UpdateDerivedProperties()
    {
        foreach (var name in new[] { nameof(LibrarySummaryText), nameof(UpdateCount), nameof(FavoriteCount), nameof(TotalScreenshotCount), nameof(TotalLibraryBytes), nameof(TotalLibrarySizeText), nameof(RecentGames), nameof(FavoriteGames), nameof(DownloadGames), nameof(ProfileName), nameof(ProfileInitials), nameof(SteamDetected) }) OnPropertyChanged(name);
    }
    private void WatcherOnChanged(object? sender, SteamLibraryChangedEventArgs e) => WpfApplication.Current.Dispatcher.InvokeAsync(() => RefreshCommand.Execute(null));
    private void NetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) => WpfApplication.Current.Dispatcher.InvokeAsync(() => IsOffline = !e.IsAvailable);
    private static AppSection ParseSection(string? value) => Enum.TryParse<AppSection>(value, true, out var section) ? section : AppSection.Home;
    private static string FormatBytes(ulong bytes) { string[] units = ["B", "KB", "MB", "GB", "TB"]; var value = (double)bytes; var i = 0; while (value >= 1024 && i < units.Length - 1) { value /= 1024; i++; } return $"{value:0.#} {units[i]}"; }

    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        NetworkChange.NetworkAvailabilityChanged -= NetworkAvailabilityChanged; _watcher.Changed -= WatcherOnChanged;
        _watcher.Stop(); _snackbarCancellation?.Cancel(); _snackbarCancellation?.Dispose(); _refreshGate.Dispose();
    }

    private sealed record NavigationEntry(AppSection Section, uint? AppId);
    private sealed class GameComparer(string sort) : System.Collections.IComparer
    {
        public int Compare(object? x, object? y)
        {
            if (x is not GameItemViewModel left || y is not GameItemViewModel right) return 0;
            var result = sort switch
            {
                "Recently updated" => Nullable.Compare(right.Manifest.LastUpdatedAt, left.Manifest.LastUpdatedAt),
                "Size" => right.Manifest.SizeOnDiskBytes.CompareTo(left.Manifest.SizeOnDiskBytes),
                "Status" => string.Compare(left.StatusText, right.StatusText, StringComparison.CurrentCultureIgnoreCase),
                _ => string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase)
            };
            return result != 0 ? result : left.AppId.CompareTo(right.AppId);
        }
    }
}
