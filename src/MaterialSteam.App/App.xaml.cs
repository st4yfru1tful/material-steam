using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using MaterialSteam.App.Artwork;
using MaterialSteam.App.Lifecycle;
using MaterialSteam.App.Settings;
using MaterialSteam.App.Theming;
using MaterialSteam.App.ViewModels;
using MaterialSteam.Core;
using MaterialSteam.Services.Logging;
using MaterialSteam.Services.Metadata;
using MaterialSteam.Services.Paths;
using MaterialSteam.Services.Settings;
using MaterialSteam.Services.Storage;
using MaterialSteam.Steam.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MaterialSteam.App;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;
    private bool _recoveryDialogShown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var paths = AppDataPaths.CreateDefault();
        paths.EnsureCreated();
        var loggerFactory = MaterialSteamLogging.CreateLoggerFactory(paths);
        _services = ConfigureServices(paths, loggerFactory).BuildServiceProvider(validateScopes: true);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        try
        {
            var mainWindow = _services.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            mainWindow.Show();
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger<App>().LogCritical(exception, "Material Steam could not start");
            System.Windows.MessageBox.Show(
                "Material Steam could not start. No Steam data was changed. Details were written to the local log folder.",
                "Material Steam", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        _services?.Dispose();
        base.OnExit(e);
    }

    private static ServiceCollection ConfigureServices(AppDataPaths paths, ILoggerFactory loggerFactory)
    {
        var services = new ServiceCollection();
        services.AddSingleton(paths);
        services.AddSingleton(loggerFactory);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));

        services.AddSingleton<ISteamInstallationService>(_ => new SteamInstallationService());
        services.AddSingleton<ISteamLibraryService>(_ => new SteamLibraryService());
        services.AddSingleton<ISteamAccountService>(_ => new SteamAccountService());
        services.AddSingleton<ISteamScreenshotService>(_ => new SteamScreenshotService());
        services.AddSingleton<ISteamRunningStateService>(_ => new SteamRunningStateService());
        services.AddSingleton<ISteamLauncherService>(_ => new SteamLauncherService());
        services.AddSingleton<ISteamLibraryWatcher>(_ => new SteamLibraryWatcher());

        services.AddSingleton(provider => new MaterialSteamDatabase(paths.DatabasePath, provider.GetRequiredService<ILogger<MaterialSteamDatabase>>()));
        services.AddSingleton<FavoritesRepository>();
        services.AddSingleton<CollectionsRepository>();
        services.AddSingleton<GameCacheRepository>();
        services.AddSingleton<MetadataCacheRepository>();
        services.AddSingleton<ArtworkCacheRepository>();
        services.AddSingleton(_ => new JsonSettingsStore<AppSettings>(paths.SettingsPath, static () => new AppSettings()));

        services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(15) });
        services.AddSingleton<ISteamStoreMetadataProvider>(provider => new SteamStoreMetadataProvider(
            provider.GetRequiredService<HttpClient>(), provider.GetRequiredService<MetadataCacheRepository>(),
            logger: provider.GetRequiredService<ILogger<SteamStoreMetadataProvider>>()));
        services.AddSingleton<GameArtworkService>();

        services.AddSingleton<ThemeService>();
        services.AddSingleton<IStartupRegistrationService>(_ => new StartupRegistrationService());
        services.AddSingleton<ITrayIconService>(_ => new TrayIconService());
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<MainWindow>();
        return services;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _services?.GetService<ILogger<App>>()?.LogError(e.Exception, "Unhandled UI exception");
        e.Handled = true;
        if (_recoveryDialogShown) return;

        _recoveryDialogShown = true;
        System.Windows.MessageBox.Show(
            "Something unexpected happened, but your Steam files were not changed. You can continue or restart Material Steam.",
            "Material Steam", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
