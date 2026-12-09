namespace AmiIptvPlayer.Application.Ports;

public interface IHistoryStore
{
    Task<IReadOnlyList<Uri>> GetRecentAsync(CancellationToken cancellationToken);

    Task AddAsync(Uri streamUrl, CancellationToken cancellationToken);

    Task ClearAsync(CancellationToken cancellationToken);
}
