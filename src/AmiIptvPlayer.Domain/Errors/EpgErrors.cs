namespace AmiIptvPlayer.Domain.Errors;

// Mensajes de error de la EPG, siempre en español (pauta 64: el de
// descarga salía en inglés en Ajustes).
public static class EpgErrors
{
    public static DomainError NotConfigured =>
        new("epg.not_configured", "EPG custom no configurada: escribe la URL de la guía en Ajustes.");

    // Pauta 60: en modo por defecto la guía se deriva de la lista
    // activa; sin lista o sin datos de acceso Xtream en su URL no hay
    // nada que descargar y se indica en Ajustes, en español.
    public static DomainError DefaultNotAvailable =>
        new(
            "epg.default_not_available",
            "EPG por defecto no disponible: la lista activa no trae usuario y contraseña de Xtream o no hay lista activa. Usa EPG custom.");

    public static DomainError InvalidFormat(string detail) =>
        new("epg.invalid_format", $"La guía descargada no es un documento XMLTV válido: {detail}");

    public static DomainError DownloadFailed(string detail) =>
        new("epg.download_failed", $"No se pudo descargar la guía de programación: {detail}");

    public static DomainError InvalidUrl =>
        new("epg.invalid_url", "La URL de la EPG no es una URL válida.");
}
