using AmiIptvParser;

namespace AmiIptvPlayer.Application.Ports;

// Carga de listas con el motor común de AmiIptvParser 1.1.0
// (PlaylistLoader/PlaylistCatalog): por URL (descargar y parsear) o
// desde texto. Cuándo refrescar lo decide la app; el cargador solo
// carga con las opciones de visualización que le pasa la app
// (agrupar repetidos, ocultar separadores, ocultar adultos).
public interface IPlaylistLoader
{
    Task<PlaylistCatalog> LoadAsync(Uri playlistUri, string userAgent, PlaylistCatalogOptions options, CancellationToken cancellationToken);

    Task<PlaylistCatalog> LoadFromTextAsync(string text, PlaylistCatalogOptions options, CancellationToken cancellationToken);
}
