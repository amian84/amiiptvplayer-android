namespace AmiIptvPlayer.Domain.Models;

// Lista guardada por el usuario. Sin interruptor de «actualizar al
// iniciar» propio (pauta 62): el único es el de Ajustes («Refrescar la
// lista al arrancar»); el campo RefreshOnStart que guardaban las
// versiones anteriores en playlists.json simplemente se ignora al leer.
// Cada lista lleva su propia configuración de EPG (pauta 69): modo
// (por defecto o custom) y, si es custom, su URL. En las listas
// guardadas antes de la pauta 69 los dos campos llegan a null y la
// migración del almacén los rellena con la configuración global
// anterior (la de la lista activa) o con «por defecto» en el resto,
// sin perder la configuración que hubiera.
public sealed record SavedPlaylist(
    string Id,
    string Name,
    Uri Url,
    string UserAgent,
    int TimeoutSeconds,
    DateTimeOffset? LastUpdatedUtc,
    EpgSourceMode? EpgMode = null,
    string? EpgCustomUrl = null)
{
    // ToString redactado: la URL de la lista y la EPG custom pueden
    // llevar credenciales y nunca deben salir en un log o mensaje.
    public override string ToString() =>
        $"SavedPlaylist {{ Id = {Id}, Name = {Name}, UrlHost = {Url?.Host}, "
        + $"EpgMode = {EpgMode}, EpgCustomUrlHost = {HostOf(EpgCustomUrl)} }}";

    private static string? HostOf(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : null;
}
