using AmiIptvParser;

namespace AmiIptvPlayer.Application.Ports;

// Copia local de las listas guardadas (pautas 53, 67 y 70): cada lista
// tiene la suya, identificada por el hash de su URL, con el JSON que
// exporta el catálogo de AmiIptvParser (la librería produce y consume
// su JSON; la app decide dónde vive y cuándo se refresca). Cambiar de
// lista activa entra con la copia de esa lista sin descargar nada. La
// copia antigua en el formato propio de la app se migra sola al
// formato de la librería la primera vez que se pide, sin perderla ni
// redescargar. La implementación nunca lanza: un fichero corrupto o
// ilegible solo significa que hay que descargar la lista de nuevo.
public interface IPlaylistCacheStore
{
    // Catálogo de la copia local de la lista con esa URL de origen, con
    // las opciones de visualización pedidas, o null si no hay copia.
    // La fecha de la copia va en PlaylistCatalog.LoadedAt.
    Task<PlaylistCatalog?> GetAsync(Uri sourceUrl, PlaylistCatalogOptions options, CancellationToken cancellationToken);

    // Guarda la copia local de una lista: el JSON exportado por el
    // catálogo, en el fichero de esa lista.
    Task SaveAsync(Uri sourceUrl, PlaylistCatalog catalog, CancellationToken cancellationToken);

    // Nº de entradas de la copia local sin cargar el catálogo entero
    // (para el contador de Ajustes), o null si no hay copia.
    Task<int?> GetEntryCountAsync(Uri sourceUrl, CancellationToken cancellationToken);

    // Borra la copia local de la lista con esa URL de origen (al borrar
    // la lista guardada). Si no hay copia, no hace nada.
    Task DeleteAsync(Uri sourceUrl, CancellationToken cancellationToken);
}
