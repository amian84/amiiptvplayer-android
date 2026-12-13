using AmiIptvParser;

namespace AmiIptvPlayer.Application.Ports;

// Carga de listas con el motor común de AmiIptvParser 1.1.0
// (PlaylistLoader/PlaylistCatalog): descargar por URL y parsear.
// Cuándo refrescar lo decide la app; el cargador solo carga con las
// opciones de visualización que le pasa la app (agrupar repetidos,
// ocultar separadores, ocultar adultos) y, si se le da, con el
// timeout de descarga configurado en esa lista como plazo total.
public interface IPlaylistLoader
{
    Task<PlaylistCatalog> LoadAsync(Uri playlistUri, string userAgent, PlaylistCatalogOptions options, CancellationToken cancellationToken, TimeSpan? downloadTimeout = null);
}
