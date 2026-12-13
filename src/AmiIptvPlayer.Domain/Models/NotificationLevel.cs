namespace AmiIptvPlayer.Domain.Models;

// Nivel de una notificación interna de la app (pauta 73): información
// (inicio de una carga), éxito (carga finalizada) o error. Solo afecta
// a cómo se presenta en la sección «Notificaciones»; nunca es una
// notificación de Android.
public enum NotificationLevel
{
    Info,
    Success,
    Error,
}
