using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Registro de notificaciones internas (pauta 73), persistente en un
// JSON local (notifications.json): sobrevive a cerrar la app, como un
// registro que se lee y se borra desplazando cada entrada. Se guardan
// como mucho MaxNotifications, las más recientes; al pasar del límite
// caen las más antiguas, para que no crezca sin fin. Cada
// notificación vive 2 días (decisión de David): pasadas 48 h se
// autoborra al cargar, al apuntar una nueva y al listar/contar.
// Las operaciones
// van en una cola en orden (cargar, apuntar, borrar, persistir), así
// una notificación lanzada antes de terminar la carga inicial no se
// pierde ni pisa las guardadas. Nunca lanza: un fallo de E/S se traga
// y el registro sigue en memoria.
public sealed class NotificationService : INotificationService
{
    public const int MaxNotifications = 100;

    // Vida de cada notificación: más de 48 h, fuera.
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(2);

    private readonly JsonFileStore<List<AppNotification>> _store;
    private readonly TimeProvider _timeProvider;
    private readonly Func<Guid> _idGenerator;
    private readonly object _lock = new();
    private List<AppNotification> _notifications = [];
    private bool _loaded;
    private bool _loadFailed;
    private Task _tail = Task.CompletedTask;

    public NotificationService(
        JsonFileStore<List<AppNotification>> store,
        TimeProvider timeProvider,
        Func<Guid>? idGenerator = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _store = store;
        _timeProvider = timeProvider;
        _idGenerator = idGenerator ?? Guid.NewGuid;
    }

    public IReadOnlyList<AppNotification> Notifications
    {
        get
        {
            lock (_lock)
            {
                PruneExpiredLocked();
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
                PruneExpiredLocked();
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
                PruneExpiredLocked();
                _notifications.Insert(
                    0,
                    new AppNotification(_idGenerator(), timestamp, level, message, IsRead: false));
                if (_notifications.Count > MaxNotifications)
                {
                    _notifications.RemoveRange(
                        MaxNotifications,
                        _notifications.Count - MaxNotifications);
                }
            }

            await PersistAsync();
        }, CancellationToken.None);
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
        }, cancellationToken);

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
        }, cancellationToken);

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
        }, cancellationToken);

    // Barrera: al completarse, el registro guardado está cargado y
    // todas las operaciones lanzadas antes han terminado (la cola va
    // en orden).
    public async Task LoadAsync(CancellationToken cancellationToken) =>
        await Enqueue(() => Task.CompletedTask, CancellationToken.None)
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

    private Task Enqueue(Func<Task> operation, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        lock (_lock)
        {
            _tail = RunAfterAsync(_tail, operation, cancellationToken);
            return _tail;
        }
    }

    private async Task RunAfterAsync(Task previous, Func<Task> operation, CancellationToken cancellationToken)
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

        if (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                // Si la carga inicial falla, la operación se ejecuta
                // igual sobre lo que haya en memoria: no se pierde.
                await EnsureLoadedAsync().ConfigureAwait(false);
                await operation().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // El registro nunca rompe la app: si persistir falla,
                // se sigue con lo que haya en memoria.
                _ = ex;
            }
        }

        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            // Un suscriptor que lanza no rompe la cola ni hace que
            // la operación lance: el servicio nunca lanza.
            _ = ex;
        }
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

        List<AppNotification>? stored;
        try
        {
            stored = await _store.ReadAsync(CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Carga inicial fallida: no se marca cargado (se
            // reintenta en la siguiente operación) y no se persiste
            // hasta que cargue, para no sobrescribir el fichero
            // guardado con solo lo de memoria.
            _ = ex;
            lock (_lock)
            {
                _loadFailed = true;
            }

            return;
        }

        bool pruned;
        lock (_lock)
        {
            // Las guardadas van detrás de las que ya hubiera en memoria
            // (si la primera carga falló, puede haber notificaciones
            // nuevas ya apuntadas) y ordenadas de más reciente a más
            // antigua, con el límite aplicado. Entradas nulas de un
            // JSON con forma corrupta se descartan.
            _notifications = _notifications
                .Concat((stored ?? []).Where(notification => notification is not null))
                .OrderByDescending(notification => notification.Timestamp)
                .Take(MaxNotifications)
                .ToList();
            pruned = PruneExpiredLocked() > 0;
            _loaded = true;
            _loadFailed = false;
        }

        if (pruned)
        {
            // El fichero queda sin las caducadas, no solo la memoria.
            await PersistAsync().ConfigureAwait(false);
        }
    }

    // Quita las notificaciones de más de 48 h (exactamente 48 h
    // aún vive). Llamar siempre bajo _lock.
    private int PruneExpiredLocked()
    {
        DateTimeOffset cutoff = _timeProvider.GetUtcNow() - MaxAge;
        return _notifications.RemoveAll(notification => notification.Timestamp < cutoff);
    }

    private async Task PersistAsync()
    {
        List<AppNotification> snapshot;
        lock (_lock)
        {
            if (_loadFailed && !_loaded)
            {
                return;
            }

            snapshot = [.. _notifications];
        }

        await _store.WriteAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
    }
}
