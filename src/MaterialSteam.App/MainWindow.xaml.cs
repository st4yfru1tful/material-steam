using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MaterialSteam.App.Lifecycle;
using MaterialSteam.App.Theming;
using MaterialSteam.App.ViewModels;
using MaterialSteam.App.Views;
using MaterialSteam.App.Windows;

namespace MaterialSteam.App;

public partial class MainWindow : System.Windows.Window
{
    private readonly ShellViewModel _viewModel;
    private readonly ITrayIconService _tray;
    private readonly ThemeService _theme;
    private bool _forceExit;
    private bool _initialized;

    public MainWindow(ShellViewModel viewModel, ITrayIconService tray, ThemeService theme)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _tray = tray ?? throw new ArgumentNullException(nameof(tray));
        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
        InitializeComponent();
        DataContext = _viewModel;

        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;
        _theme.ThemeChanged += Theme_ThemeChanged;
        _tray.OpenRequested += Tray_OpenRequested;
        _tray.LibraryRequested += Tray_LibraryRequested;
        _tray.DownloadsRequested += Tray_DownloadsRequested;
        _tray.RecentGameRequested += Tray_RecentGameRequested;
        _tray.ExitRequested += Tray_ExitRequested;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        await _viewModel.InitializeAsync();
        UpdateTray();
        UpdateResponsiveLayout(ActualWidth);
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        Loaded -= MainWindow_Loaded; Closed -= MainWindow_Closed;
        _viewModel.PropertyChanged -= ViewModel_PropertyChanged; _theme.ThemeChanged -= Theme_ThemeChanged;
        _tray.OpenRequested -= Tray_OpenRequested; _tray.LibraryRequested -= Tray_LibraryRequested;
        _tray.DownloadsRequested -= Tray_DownloadsRequested; _tray.RecentGameRequested -= Tray_RecentGameRequested;
        _tray.ExitRequested -= Tray_ExitRequested;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellViewModel.CloseToTray) or nameof(ShellViewModel.RecentGames)) UpdateTray();
        if (e.PropertyName == nameof(ShellViewModel.IsCommandPaletteOpen) && _viewModel.IsCommandPaletteOpen)
            Dispatcher.BeginInvoke(() => { CommandPaletteBox.Focus(); CommandPaletteBox.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void UpdateTray()
    {
        _tray.SetRecentlyPlayed(_viewModel.RecentGames.Select(game => new TrayRecentGame(game.AppId, game.Name)));
        _tray.SetEnabled(_viewModel.CloseToTray || !IsVisible);
    }

    private void Tray_OpenRequested(object? sender, EventArgs e) => ShowFromTray();
    private void Tray_LibraryRequested(object? sender, EventArgs e) { ShowFromTray(); _viewModel.Navigate(AppSection.Library); }
    private void Tray_DownloadsRequested(object? sender, EventArgs e) { ShowFromTray(); _viewModel.Navigate(AppSection.Downloads); }
    private void Tray_RecentGameRequested(object? sender, RecentGameRequestedEventArgs e)
    {
        ShowFromTray();
        var game = _viewModel.Games.FirstOrDefault(item => item.AppId == e.Game.AppId);
        if (game is not null) _viewModel.Navigate(AppSection.GameDetails, game);
    }
    private void Tray_ExitRequested(object? sender, EventArgs e) { _forceExit = true; _tray.SetEnabled(false); Close(); }

    private void ShowFromTray()
    {
        Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate(); Topmost = true; Topmost = false; Focus();
    }

    private void Window_SourceInitialized(object? sender, EventArgs e) => WindowEffects.ApplyModernBackdrop(this, _theme.IsDark);
    private void Theme_ThemeChanged(object? sender, EventArgs e) => WindowEffects.ApplyModernBackdrop(this, _theme.IsDark);
    private void Window_StateChanged(object? sender, EventArgs e) => MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeButton_Click(object sender, RoutedEventArgs e) => ToggleMaximize();
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    private void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindVisualParent<System.Windows.Controls.Primitives.ButtonBase>(e.OriginalSource as DependencyObject) is not null) return;
        if (e.ClickCount == 2) ToggleMaximize(); else if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateResponsiveLayout(e.NewSize.Width);
    private void UpdateResponsiveLayout(double width)
    {
        var compact = width < 1040;
        NavigationRail.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        NavigationRailColumn.Width = compact ? new GridLength(0) : new GridLength(96);
        BottomNavigation.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        BottomNavRow.Height = compact ? new GridLength(68) : new GridLength(0);
        TitleSearchButton.Visibility = width < 980 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_forceExit || !_viewModel.CloseToTray) return;
        e.Cancel = true; Hide(); _tray.SetEnabled(true);
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (control && e.Key == Key.K) { _viewModel.OpenCommandPaletteCommand.Execute(null); e.Handled = true; }
        else if (control && e.Key == Key.F) { FocusLibrarySearch(); e.Handled = true; }
        else if (control && e.Key == Key.OemComma) { _viewModel.Navigate(AppSection.Settings); e.Handled = true; }
        else if (alt && e.Key == Key.Left && _viewModel.BackCommand.CanExecute(null)) { _viewModel.BackCommand.Execute(null); e.Handled = true; }
        else if (alt && e.Key == Key.Right && _viewModel.ForwardCommand.CanExecute(null)) { _viewModel.ForwardCommand.Execute(null); e.Handled = true; }
        else if (e.Key == Key.Escape && _viewModel.IsCommandPaletteOpen) { _viewModel.CloseCommandPaletteCommand.Execute(null); e.Handled = true; }
        else if (e.Key == Key.F5 && _viewModel.RefreshCommand.CanExecute(null)) { _viewModel.RefreshCommand.Execute(null); e.Handled = true; }
    }

    private void CommandPaletteBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Down && CommandResultsList.Items.Count > 0)
        {
            CommandResultsList.SelectedIndex = 0;
            if (CommandResultsList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem item) item.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _viewModel.CommandResults.FirstOrDefault() is { } result && result.Command.CanExecute(result.Parameter))
        {
            result.Command.Execute(result.Parameter); e.Handled = true;
        }
    }

    private void FocusLibrarySearch()
    {
        if (_viewModel.CurrentSection != AppSection.Library) _viewModel.Navigate(AppSection.Library);
        Dispatcher.BeginInvoke(() => FindVisualChild<LibraryView>(PageHost)?.FocusSearch(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child); if (nested is not null) return nested;
        }
        return null;
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T match) return match;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }
}
