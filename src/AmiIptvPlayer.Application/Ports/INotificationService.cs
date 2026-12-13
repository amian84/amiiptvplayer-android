using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

// Registro de notificaciones internas de la app (pauta 73): eventos
// como «iniciando la carga de la EPG», «carga de la EPG finalizada con
// éxito» o cualquier error, visibles en la sección «Notificaciones»
// del menú y borrables desplazándolas. Solo dentro de la app: nunca
// notificaciones reales de Android ni nada que vaya a su gestor de
// notificaciones. El servicio nunca lanza: si persistir falla, el
// error se traga, porque un fallo del registro no puede romper la
// app. Los textos van en español y nunca llevan URLs, que pueden
// contener credenciales.
public interface INotificationService
{
    // Notificaciones actuales, las más recientes primero.
    IReadOnlyList<AppNotification> Notifications { get; }

    // Cuántas quedan sin leer (para el indicador del menú).
    int UnreadCount { get; }

    // Se dispara tras cada cambio (nueva notificación, borrado,
    // marcadas como leídas, carga inicial), en el hilo que completó
    // la operación: quien actualice la UI debe llevarlo a su hilo.
    event EventHandler? Changed;

    // Apunta una notificación nueva, sin bloquear a quien llama: la
    // persistencia va por detrás, en orden con el resto de
    // operaciones.
    void Notify(NotificationLevel level, string message);

    // Borra una notificación (desplazarla en la lista).
    Task DismissAsync(Guid id, CancellationToken cancellationToken);

    // Marca todas como leídas (al abrir la sección).
    Task MarkAllReadAsync(CancellationToken cancellationToken);

    // Borra todas las notificaciones.
    Task ClearAllAsync(CancellationToken cancellationToken);

    // Espera a que el registro persistido esté cargado y a que las
    // operaciones ya lanzadas hayan terminado.
    Task LoadAsync(CancellationToken cancellationToken);
}
