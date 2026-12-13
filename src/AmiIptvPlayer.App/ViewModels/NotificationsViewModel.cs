using System.Collections.ObjectModel;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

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

    public NotificationsViewModel(
        INotificationService notificationService,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(notificationService);
        _notificationService = notificationService;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public ObservableCollection<NotificationItemViewModel> Items { get; } = [];

    [ObservableProperty]
    private bool _hasNotifications;

    // Al aparecer la página: se espera a que el registro guardado esté
    // cargado, se muestran las notificaciones y se marcan como
    // leídas. Sin spinner: es una lista local pequeña.
    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        await _notificationService.LoadAsync(cancellationToken);
        Refresh();
        await _notificationService.MarkAllReadAsync(cancellationToken);
    }

    // Reconstruye la lista desde el registro (la página lo llama
    // cuando el servicio avisa de un cambio con la sección en
    // pantalla, p. ej. termina un refresco en segundo plano).
    public void Refresh()
    {
        DateTimeOffset now = _timeProvider.GetLocalNow();
        Items.Clear();
        foreach (AppNotification notification in _notificationService.Notifications)
        {
            Items.Add(new NotificationItemViewModel(notification, DismissCommand, now));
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

        await _notificationService.DismissAsync(item.Notification.Id, cancellationToken);
        Refresh();
    }

    [RelayCommand]
    private async Task ClearAllAsync(CancellationToken cancellationToken)
    {
        await _notificationService.ClearAllAsync(cancellationToken);
        Refresh();
    }
}
