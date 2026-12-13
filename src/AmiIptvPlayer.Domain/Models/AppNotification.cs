namespace AmiIptvPlayer.Domain.Models;

// Notificación interna de la app (pauta 73): un evento del registro
// que se ve en la sección «Notificaciones» del menú (inicio, fin con
// éxito y errores de las cargas de lista y EPG, errores de
// reproducción…), con su hora y su texto en español. Es solo dentro de
// la app: nunca va al gestor de notificaciones de Android. El texto
// nunca lleva URLs, que pueden contener credenciales.
public sealed record AppNotification(
    Guid Id,
    DateTimeOffset Timestamp,
    NotificationLevel Level,
    string Message,
    bool IsRead);
