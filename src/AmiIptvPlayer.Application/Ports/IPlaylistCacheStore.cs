using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

// Caché local de las listas guardadas con su fecha de carga (pautas
// 53 y 67): cada lista tiene su propia copia, identificada por el hash
// de su URL, así cambiar de lista activa entra con la copia de esa
// lista sin descargar nada. La implementación nunca lanza: un fichero
// corrupto o ilegible solo significa que hay que descargar la lista de
// nuevo.
public interface IPlaylistCacheStore
{
    // Copia local de la lista con esa URL de origen, o null si no hay.
    Task<CachedPlaylist?> GetAsync(Uri sourceUrl, CancellationToken cancellationToken);

    Task SaveAsync(CachedPlaylist cached, CancellationToken cancellationToken);

    // Borra la copia local de la lista con esa URL de origen (al borrar
    // la lista guardada). Si no hay copia, no hace nada.
    Task DeleteAsync(Uri sourceUrl, CancellationToken cancellationToken);
}
