using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

// Caché local de la lista activa con su fecha de carga (pauta 53).
// La implementación nunca lanza: un fichero corrupto o ilegible solo
// significa que hay que descargar la lista de nuevo.
public interface IPlaylistCacheStore
{
    Task<CachedPlaylist?> GetAsync(CancellationToken cancellationToken);

    Task SaveAsync(CachedPlaylist cached, CancellationToken cancellationToken);
}
