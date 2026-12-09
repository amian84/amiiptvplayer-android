using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

public interface IEpgGuideStore
{
    Task<EpgGuide?> GetAsync(CancellationToken cancellationToken);

    Task SaveAsync(EpgGuide guide, CancellationToken cancellationToken);

    Task ClearAsync(CancellationToken cancellationToken);
}
