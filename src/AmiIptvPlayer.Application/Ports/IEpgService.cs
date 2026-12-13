using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;

namespace AmiIptvPlayer.Application.Ports;

// Guía EPG de una lista guardada (pauta 69): la configuración (por
// defecto o custom, y su URL si es custom) vive en la propia lista y
// la copia local de la guía también es por lista. Todas las
// operaciones reciben la lista de la que se quiere la guía; al cambiar
// de lista activa se usa la EPG de esa lista sin redescargar si hay
// copia vigente.
public interface IEpgService
{
    // Descarga la guía de la fuente configurada en la lista y la deja
    // como su copia local.
    Task<Result<EpgGuide>> RefreshAsync(SavedPlaylist playlist, CancellationToken cancellationToken);

    // Guía de la copia local de la lista, si vino de la fuente que la
    // lista tiene configurada ahora; null si no hay copia válida.
    Task<EpgGuide?> GetCachedGuideAsync(SavedPlaylist playlist, CancellationToken cancellationToken);

    Task<DateTimeOffset?> GetLastUpdatedAsync(SavedPlaylist playlist, CancellationToken cancellationToken);
}
