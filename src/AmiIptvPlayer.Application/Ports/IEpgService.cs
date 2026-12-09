using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;

namespace AmiIptvPlayer.Application.Ports;

public interface IEpgService
{
    Task<string?> GetEpgUrlAsync(CancellationToken cancellationToken);

    Task<Result> SaveEpgUrlAsync(string? url, CancellationToken cancellationToken);

    Task<Result<EpgGuide>> RefreshAsync(CancellationToken cancellationToken);

    Task<Result<EpgGuide>> LoadFromUrlAsync(string url, CancellationToken cancellationToken);

    Task<EpgGuide?> GetCachedGuideAsync(CancellationToken cancellationToken);

    Task<DateTimeOffset?> GetLastUpdatedAsync(CancellationToken cancellationToken);
}
