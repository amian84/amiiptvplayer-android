using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Registro de notificaciones internas (pauta 73), persistente en un
// JSON local (notifications.json): sobrevive a cerrar la app, como un
// registro que se lee y se borra desplazando cada entrada. Se guardan
// como mucho MaxNotifications, las más recientes; al pasar del límite
// caen las más antiguas, para que no crezca sin fin. Las operaciones
// van en una cola en orden (cargar, apuntar, borrar, persistir), así
// una notificación lanzada antes de terminar la carga inicial no se
// pierde ni pisa las guardadas. Nunca lanza: un fallo de E/S se traga
// y el registro sigue en memoria.
public sealed class NotificationService : INotificationService
{
    public const int MaxNotifications = 100;

    private readonly JsonFileStore<List<AppNotification>> _store;
    private readonly TimeProvider _timeProvider;
    private readonly object _lock = new();
    private List<AppNotification> _notifications = [];
    private bool _loaded;
    private Task _tail = Task.CompletedTask;

    public NotificationService(JsonFileStore<List<AppNotification>> store, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _store = store;
        _timeProvider = timeProvider;
    }

    public IReadOnlyList<AppNotification> Notifications
    {
        get
        {
            lock (_lock)
            {
                return [.. _notifications];
            }
        }
    }

    public int UnreadCount
    {
        get
        {
            lock (_lock)
            {
                return _notifications.Count(notification => !notification.IsRead);
            }
        }
    }

    public event EventHandler? Changed;

    public void Notify(NotificationLevel level, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        DateTimeOffset timestamp = _timeProvider.GetLocalNow();
        _ = Enqueue(async () =>
        {
            lock (_lock)
            {
                _notifications.Insert(
                    0,
                    new AppNotification(Guid.NewGuid(), timestamp, level, message, IsRead: false));
                if (_notifications.Count > MaxNotifications)
                {
                    _notifications.RemoveRange(
                        MaxNotifications,
                        _notifications.Count - MaxNotifications);
                }
            }

            await PersistAsync();
        });
    }

    public Task DismissAsync(Guid id, CancellationToken cancellationToken) =>
        Enqueue(async () =>
        {
            bool removed;
            lock (_lock)
            {
                removed = _notifications.RemoveAll(notification => notification.Id == id) > 0;
            }

            if (removed)
            {
                await PersistAsync();
            }
        });

    public Task MarkAllReadAsync(CancellationToken cancellationToken) =>
        Enqueue(async () =>
        {
            bool changed;
            lock (_lock)
            {
                changed = _notifications.Any(notification => !notification.IsRead);
                if (changed)
                {
                    _notifications = _notifications
                        .Select(notification => notification with { IsRead = true })
                        .ToList();
                }
            }

            if (changed)
            {
                await PersistAsync();
            }
        });

    public Task ClearAllAsync(CancellationToken cancellationToken) =>
        Enqueue(async () =>
        {
            bool changed;
            lock (_lock)
            {
                changed = _notifications.Count > 0;
                _notifications = [];
            }

            if (changed)
            {
                await PersistAsync();
            }
        });

    // Barrera: al completarse, el registro guardado está cargado y
    // todas las operaciones lanzadas antes han terminado (la cola va
    // en orden).
    public Task LoadAsync(CancellationToken cancellationToken) =>
        Enqueue(() => Task.CompletedTask);

    private Task Enqueue(Func<Task> operation)
    {
        lock (_lock)
        {
            _tail = RunAfterAsync(_tail, operation);
            return _tail;
        }
    }

    private async Task RunAfterAsync(Task previous, Func<Task> operation)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // La operación anterior ya tragó su fallo; la cola sigue.
            _ = ex;
        }

        try
        {
            await EnsureLoadedAsync().ConfigureAwait(false);
            await operation().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // El registro nunca rompe la app: si cargar o persistir
            // falla, se sigue con lo que haya en memoria.
            _ = ex;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task EnsureLoadedAsync()
    {
        lock (_lock)
        {
            if (_loaded)
            {
                return;
            }
        }

        List<AppNotification>? stored = await _store.ReadAsync(CancellationToken.None)
            .ConfigureAwait(false);
        lock (_lock)
        {
            // Las guardadas van detrás de las que ya hubiera en memoria
            // (no debería haber ninguna antes de cargar, la cola lo
            // garantiza, pero así nada se pierde) y ordenadas de más
            // reciente a más antigua, con el límite aplicado.
            _notifications = _notifications
                .Concat(stored ?? [])
                .OrderByDescending(notification => notification.Timestamp)
                .Take(MaxNotifications)
                .ToList();
            _loaded = true;
        }
    }

    private async Task PersistAsync()
    {
        List<AppNotification> snapshot;
        lock (_lock)
        {
            snapshot = [.. _notifications];
        }

        await _store.WriteAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
    }
}
