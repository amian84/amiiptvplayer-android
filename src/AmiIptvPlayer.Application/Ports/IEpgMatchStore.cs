using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

public interface IEpgMatchStore
{
    Task<EpgMatchSet?> GetAsync(CancellationToken cancellationToken);

    Task SaveAsync(EpgMatchSet matches, CancellationToken cancellationToken);
}
