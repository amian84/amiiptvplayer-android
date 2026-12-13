using System.Collections.ObjectModel;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AmiIptvPlayer.App.ViewModels;

// Sección «Notificaciones» del menú (pauta 73): el registro interno
// de eventos de la app (cargas de lista y EPG, errores), las más
// recientes arriba, cada una borrable desplazándola. Solo dentro de
// la app: nada de notificaciones de Android. Al abrir la sección se
// marcan todas como leídas (el indicador del menú se apaga), pero los
// items conservan la marca de no leída con la que llegaron.
public sealed partial class NotificationsViewModel : ObservableObject
{
    private readonly INotificationService _notificationService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NotificationsViewModel> _logger;

    // Ids que llegaron sin leer al abrir la sección: aunque el
    // registro ya las marque leídas y la página reconstruya la lista
    // con cada cambio del servicio, estos items siguen viéndose en
    // negrita hasta la próxima apertura. Las que lleguen nuevas con
    // la sección en pantalla se ven sin leer por su propio IsRead.
    private HashSet<Guid> _unreadSnapshot = [];

    public NotificationsViewModel(
        INotificationService notificationService,
        TimeProvider? timeProvider = null,
        ILogger<NotificationsViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(notificationService);
        _notificationService = notificationService;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<NotificationsViewModel>.Instance;
    }

    public ObservableCollection<NotificationItemViewModel> Items { get; } = [];

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasNotifications;

    // Orden de la lista (decisión David 2026-12-13): más reciente
    // primero por defecto, invertible con el botón de la página.
    private bool _newestFirst = true;

    public string SortOrderText => _newestFirst ? "Más recientes primero" : "Más antiguas primero";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string? _statusMessage;

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    // Al aparecer la página: se espera a que el registro guardado esté
    // cargado, se muestran las notificaciones y se marcan como
    // leídas, con el overlay de carga como el resto de secciones.
    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            await _notificationService.LoadAsync(cancellationToken);
            _unreadSnapshot = _notificationService.Notifications
                .Where(notification => !notification.IsRead)
                .Select(notification => notification.Id)
                .ToHashSet();
            Refresh();
            await _notificationService.MarkAllReadAsync(cancellationToken);
            StatusMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudieron cargar las notificaciones.";
            LogLoadFailed(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ToggleSortOrder()
    {
        _newestFirst = !_newestFirst;
        OnPropertyChanged(nameof(SortOrderText));
        Refresh();
    }

    // Reconstruye la lista desde el registro (la página lo llama
    // cuando el servicio avisa de un cambio con la sección en
    // pantalla, p. ej. termina un refresco en segundo plano).
    public void Refresh()
    {
        DateTimeOffset now = _timeProvider.GetLocalNow();
        Items.Clear();
        IEnumerable<AppNotification> ordered = _newestFirst
            ? _notificationService.Notifications.OrderByDescending(notification => notification.Timestamp)
            : _notificationService.Notifications.OrderBy(notification => notification.Timestamp);
        foreach (AppNotification notification in ordered)
        {
            bool isUnread = !notification.IsRead || _unreadSnapshot.Contains(notification.Id);
            Items.Add(new NotificationItemViewModel(notification, DismissCommand, now, isUnread));
        }

        HasNotifications = Items.Count > 0;
    }

    // Borrar una notificación desplazándola (swipe): sale del
    // registro persistido y de la lista.
    [RelayCommand]
    private async Task DismissAsync(NotificationItemViewModel? item, CancellationToken cancellationToken)
    {
        if (item is null)
        {
            return;
        }

        try
        {
            await _notificationService.DismissAsync(item.Notification.Id, cancellationToken);
            _unreadSnapshot.Remove(item.Notification.Id);
            Refresh();
            StatusMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudo borrar la notificación.";
            LogDismissFailed(ex);
        }
    }

    [RelayCommand]
    private async Task ClearAllAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _notificationService.ClearAllAsync(cancellationToken);
            _unreadSnapshot.Clear();
            Refresh();
            StatusMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudieron borrar las notificaciones.";
            LogClearAllFailed(ex);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the notifications.")]
    private partial void LogLoadFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to dismiss a notification.")]
    private partial void LogDismissFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to clear the notifications.")]
    private partial void LogClearAllFailed(Exception exception);
}
