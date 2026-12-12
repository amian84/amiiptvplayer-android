namespace AmiIptvPlayer.Domain.Errors;

// Mensajes de error de la lista, siempre en español: se muestran en
// la pantalla de arranque, en Canales y en Mis listas.
public static class PlaylistErrors
{
    public static DomainError InvalidFormat(string detail) =>
        new("playlist.invalid_format", $"La lista no es una lista M3U válida: {detail}");

    public static DomainError DownloadFailed(string detail) =>
        new("playlist.download_failed", $"No se pudo descargar la lista: {detail}");

    public static DomainError InvalidUrl =>
        new("playlist.invalid_url", "La URL de la lista no es una URL válida.");

    public static DomainError Cancelled =>
        new("playlist.cancelled", "La carga de la lista se canceló.");
}
