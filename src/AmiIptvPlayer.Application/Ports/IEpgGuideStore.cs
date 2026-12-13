using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

// Copia local de la guía EPG por lista (pauta 69): cada lista guardada
// tiene su guía cacheada, igual que su copia de la lista, para que
// cambiar de lista activa no redescargue la guía ni mezcle guías entre
// listas. La guía única anterior a la pauta 69 se aprovecha si es de
// la fuente de la lista que la pide (GetLegacyAsync/ClearLegacyAsync:
// el servicio la migra a la copia de esa lista).
public interface IEpgGuideStore
{
    Task<EpgGuide?> GetAsync(string playlistId, CancellationToken cancellationToken);

    Task SaveAsync(string playlistId, EpgGuide guide, CancellationToken cancellationToken);

    Task ClearAsync(string playlistId, CancellationToken cancellationToken);

    // Borra la copia de la guía de una lista (al borrar la lista).
    Task DeleteAsync(string playlistId, CancellationToken cancellationToken);

    // Guía única guardada antes de la pauta 69, si aún queda.
    Task<EpgGuide?> GetLegacyAsync(CancellationToken cancellationToken);

    Task ClearLegacyAsync(CancellationToken cancellationToken);
}
