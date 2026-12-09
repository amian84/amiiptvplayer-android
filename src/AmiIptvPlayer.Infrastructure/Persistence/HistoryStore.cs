using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.Infrastructure.Persistence;

public sealed class HistoryStore : IHistoryStore
{
    private const int MaxEntries = 50;

    private readonly JsonFileStore<List<string>> _store;

    public HistoryStore()
    {
        _store = new JsonFileStore<List<string>>("history.json");
    }

    public async Task<IReadOnlyList<Uri>> GetRecentAsync(CancellationToken cancellationToken)
    {
        List<string>? stored = await _store.ReadAsync(cancellationToken);
        return stored is null
            ? []
            : stored.Select(value => new Uri(value)).ToList();
    }

    public async Task AddAsync(Uri streamUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(streamUrl);
        List<string> stored = await _store.ReadAsync(cancellationToken) ?? [];
        stored.Remove(streamUrl.AbsoluteUri);
        stored.Insert(0, streamUrl.AbsoluteUri);
        if (stored.Count > MaxEntries)
        {
            stored.RemoveRange(MaxEntries, stored.Count - MaxEntries);
        }

        await _store.WriteAsync(stored, cancellationToken);
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        List<string>? stored = await _store.ReadAsync(cancellationToken);
        if (stored is not null && stored.Count > 0)
        {
            await _store.WriteAsync([], cancellationToken);
        }
    }
}
