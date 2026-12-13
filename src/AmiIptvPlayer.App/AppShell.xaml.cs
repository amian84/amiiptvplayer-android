using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.Views;
using AmiIptvPlayer.Application.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AmiIptvPlayer.App;

public sealed partial class AppShell : Shell
{
    private INotificationService? _notificationService;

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
        if (_notificationService is not null)
        {
            return;
        }

        _notificationService = Handler?.MauiContext?.Services
            .GetService<INotificationService>();
        if (_notificationService is null)
        {
            return;
        }

        _notificationService.Changed += OnNotificationsChanged;
        UpdateNotificationsTitle();
        // La carga inicial va con dueño (SafeFireAndForget): un fallo
        // al leer el registro queda en el log, no en una tarea
        // descartada sin observar.
        ILogger<AppShell> logger = Handler?.MauiContext?.Services
            .GetService<ILogger<AppShell>>() ?? NullLogger<AppShell>.Instance;
        _ = SafeFireAndForget.RunAsync(
            _notificationService.LoadAsync(CancellationToken.None),
            logger);
    }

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
