namespace AmiIptvPlayer.Domain.Models;

// Lista guardada por el usuario. Sin interruptor de «actualizar al
// iniciar» propio (pauta 62): el único es el de Ajustes («Refrescar la
// lista al arrancar»); el campo RefreshOnStart que guardaban las
// versiones anteriores en playlists.json simplemente se ignora al leer.
public sealed record SavedPlaylist(
    string Id,
    string Name,
    Uri Url,
    string UserAgent,
    int TimeoutSeconds,
    DateTimeOffset? LastUpdatedUtc);
