using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views;
using AmiIptvPlayer.Application.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AmiIptvPlayer.App;

public sealed partial class AppShell : Shell
{
    private INotificationService? _notificationService;
    private ChangelogViewModel? _changelogViewModel;
    private bool _exitPromptShown;

    public AppShell()
    {
        InitializeComponent();
        VersionLabel.Text = $"Versión {AppInfo.VersionString}";
        Routing.RegisterRoute(nameof(PlayerPage), typeof(PlayerPage));
        Routing.RegisterRoute(nameof(AddPlaylistPage), typeof(AddPlaylistPage));
        Routing.RegisterRoute(nameof(ThemesPage), typeof(ThemesPage));
        Routing.RegisterRoute(nameof(SeriesDetailPage), typeof(SeriesDetailPage));
        Routing.RegisterRoute(nameof(MovieDetailPage), typeof(MovieDetailPage));
        Routing.RegisterRoute(nameof(EpisodeDetailPage), typeof(EpisodeDetailPage));
        Routing.RegisterRoute(nameof(MoviesAllPage), typeof(MoviesAllPage));
    }

    // Indicador de notificaciones sin leer en el menú (pauta 73): el
    // título lleva el número entre paréntesis. AppShell se crea con
    // `new`, nunca desde DI (pauta 46), así que el servicio se resuelve
    // cuando el handler ya existe.
    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        IServiceProvider? services = Handler?.MauiContext?.Services;
        if (services is null)
        {
            return;
        }

        ILogger<AppShell> logger = services.GetService<ILogger<AppShell>>()
            ?? NullLogger<AppShell>.Instance;

        // Puntito rojo de «Novedades» sin leer: se resuelve el
        // ViewModel (singleton) y se escucha su cambio de estado
        // para repintar el título del menú al leerlas. Va
        // independiente del servicio de notificaciones: que este
        // no esté no debe dejar «Novedades» sin puntito.
        if (_changelogViewModel is null)
        {
            _changelogViewModel = services.GetService<ChangelogViewModel>();
            if (_changelogViewModel is not null)
            {
                _changelogViewModel.UnreadStateChanged += OnChangelogUnreadStateChanged;
                UpdateChangelogTitle();
                _ = SafeFireAndForget.RunAsync(
                    _changelogViewModel.RefreshUnreadStateAsync(),
                    logger);
            }
        }

        if (_notificationService is null)
        {
            _notificationService = services.GetService<INotificationService>();
            if (_notificationService is not null)
            {
                _notificationService.Changed += OnNotificationsChanged;
                UpdateNotificationsTitle();
                // La carga inicial va con dueño (SafeFireAndForget): un fallo
                // al leer el registro queda en el log, no en una tarea
                // descartada sin observar.
                _ = SafeFireAndForget.RunAsync(
                    _notificationService.LoadAsync(CancellationToken.None),
                    logger);
            }
        }
    }

    // Botón atrás de Android (pauta de David, 2026-12-14): desde
    // cualquier sección vuelve a Inicio en vez de cerrar la app, y
    // desde Inicio pide confirmación antes de salir. Las páginas
    // apiladas (fichas, reproductor…) y el menú abierto conservan el
    // comportamiento por defecto de Shell.
    protected override bool OnBackButtonPressed()
    {
        BackNavigationAction action = BackNavigationPolicy.Decide(
            CurrentState?.Location?.OriginalString,
            Navigation?.NavigationStack?.Count ?? 1,
            FlyoutIsPresented);
        switch (action)
        {
            case BackNavigationAction.GoHome:
                _ = SafeFireAndForget.RunAsync(
                    GoToAsync(BackNavigationPolicy.HomeRoute),
                    NullLogger<AppShell>.Instance);
                return true;
            case BackNavigationAction.ConfirmExit:
                if (!_exitPromptShown)
                {
                    _exitPromptShown = true;
                    _ = SafeFireAndForget.RunAsync(
                        ConfirmExitAsync(),
                        NullLogger<AppShell>.Instance);
                }

                return true;
            default:
                return base.OnBackButtonPressed();
        }
    }

    private async Task ConfirmExitAsync()
    {
        try
        {
            bool exit = await DisplayAlertAsync(
                "Salir",
                "¿Quieres salir de AmiIptvPlayer?",
                "Salir",
                "Cancelar");
            if (exit)
            {
                Microsoft.Maui.Controls.Application.Current?.Quit();
            }
        }
        finally
        {
            _exitPromptShown = false;
        }
    }

    private void OnChangelogUnreadStateChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(UpdateChangelogTitle);

    private void UpdateChangelogTitle() =>
        ChangelogFlyoutItem.Title = _changelogViewModel?.HasUnreadNews == true
            ? "Novedades 🔴"
            : "Novedades";

    private void OnNotificationsChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(UpdateNotificationsTitle);

    private void UpdateNotificationsTitle()
    {
        int unread = _notificationService?.UnreadCount ?? 0;
        NotificationsFlyoutItem.Title = unread > 0
            ? $"Notificaciones ({unread})"
            : "Notificaciones";
    }
}
