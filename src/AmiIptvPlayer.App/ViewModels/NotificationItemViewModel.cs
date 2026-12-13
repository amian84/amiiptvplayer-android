using System.Globalization;
using System.Windows.Input;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.ViewModels;

// Una notificación interna en la lista de la sección «Notificaciones»
// (pauta 73): hora, texto en español y nivel, con su comando de
// borrado para el gesto de desplazarla. Las no leídas se marcan con
// un punto y el texto en negrita; al abrir la sección se marcan
// todas como leídas, pero el item conserva cómo llegó para que se
// vea qué era nuevo.
public sealed class NotificationItemViewModel
{
    private readonly DateTimeOffset _now;

    public NotificationItemViewModel(
        AppNotification notification,
        ICommand dismissCommand,
        DateTimeOffset now,
        bool? isUnread = null)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentNullException.ThrowIfNull(dismissCommand);
        Notification = notification;
        DismissCommand = dismissCommand;
        _now = now;
        IsUnread = isUnread ?? !notification.IsRead;
    }

    public AppNotification Notification { get; }

    public string Message => Notification.Message;

    // Cómo se ve en la lista: el ViewModel puede conservar la marca
    // de no leída con la que llegó aunque el registro ya la haya
    // marcado leída al abrir la sección.
    public bool IsUnread { get; }

    // Hora local de la notificación; si es de otro día, también la
    // fecha, porque el registro persiste entre sesiones.
    public string TimeText
    {
        get
        {
            // La hora se convierte al desplazamiento de «ahora», que
            // viene del TimeProvider inyectado en el ViewModel: así la
            // zona manda el reloj inyectado y no la del sistema (en
            // producción coinciden; en tests, no).
            DateTimeOffset timestamp = Notification.Timestamp.ToOffset(_now.Offset);
            return timestamp.Date == _now.Date
                ? timestamp.ToString("HH:mm", CultureInfo.CurrentCulture)
                : timestamp.ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture);
        }
    }

    // Color del punto de nivel: verde azulado fijo para información
    // (no sigue el acento que elija el usuario en Temas), verde para
    // éxito y rojo para error (mismos tonos en claro y oscuro).
    public string LevelColorHex => Notification.Level switch
    {
        NotificationLevel.Success => "#43A047",
        NotificationLevel.Error => "#E53935",
        _ => "#14B8A6",
    };

    public ICommand DismissCommand { get; }
}
