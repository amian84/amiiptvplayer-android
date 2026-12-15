namespace AmiIptvPlayer.Application.Configuration;

// Lista guardada tal como viaja en el fichero de configuración
// exportado: JSON portable y versionado, sin nada específico de
// Android, para poder importarlo mañana en otra app de AmiIptv
// (Windows, Linux, Mac). La URL puede llevar credenciales: es la
// configuración del propio usuario para sí mismo y la UI avisa de
// que el fichero se guarde en sitio seguro. Nunca va a logs.
public sealed record ExportedPlaylist(
    string Id,
    string Name,
    string Url,
    string UserAgent,
    int TimeoutSeconds,
    string EpgMode,
    string? EpgCustomUrl)
{
    // ToString redactado, como SavedPlaylist: ni la URL de la lista
    // ni la EPG custom deben salir en un log o mensaje.
    public override string ToString() =>
        $"ExportedPlaylist {{ Id = {Id}, Name = {Name}, EpgMode = {EpgMode} }}";
}
