using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

// Implementación sin efecto del registro de notificaciones internas:
// para los constructores que no reciben un INotificationService real
// (tests y servicios creados a mano). Las llamadas no apuntan nada ni
// fallan.
public sealed class NullNotificationService : INotificationService
{
    public static readonly NullNotificationService Instance = new();

    private NullNotificationService()
    {
    }

    public IReadOnlyList<AppNotification> Notifications => [];

    public int UnreadCount => 0;

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public void Notify(NotificationLevel level, string message)
    {
    }

    public Task DismissAsync(Guid id, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task MarkAllReadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ClearAllAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
