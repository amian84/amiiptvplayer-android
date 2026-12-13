using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

// Matching canal -> canal EPG guardado en local, por lista (pauta 69):
// cada lista conserva el suyo y cambiar de lista no lo regenera si la
// guía y la fuente siguen siendo las mismas. El matching único
// anterior a la pauta 69 se migra solo a la lista que lo calculó.
public interface IEpgMatchStore
{
    Task<EpgMatchSet?> GetAsync(string playlistId, CancellationToken cancellationToken);

    Task SaveAsync(EpgMatchSet matches, CancellationToken cancellationToken);

    // Borra el matching de una lista (al borrar la lista).
    Task DeleteAsync(string playlistId, CancellationToken cancellationToken);
}
