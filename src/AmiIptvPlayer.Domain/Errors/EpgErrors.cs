namespace AmiIptvPlayer.Domain.Errors;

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
        new("epg.invalid_format", $"The EPG data is not a valid XMLTV document: {detail}");

    public static DomainError DownloadFailed(string detail) =>
        new("epg.download_failed", $"The EPG data could not be downloaded: {detail}");

    public static DomainError InvalidUrl =>
        new("epg.invalid_url", "The EPG URL is not a valid absolute URL.");
}
