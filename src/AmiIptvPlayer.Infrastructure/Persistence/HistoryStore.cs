using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.Infrastructure.Persistence;

public sealed class HistoryStore : IHistoryStore
{
    private const int MaxEntries = 50;

    private readonly JsonFileStore<List<string>> _store;

    public HistoryStore(JsonFileStore<List<string>> store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public async Task<IReadOnlyList<Uri>> GetRecentAsync(CancellationToken cancellationToken)
    {
        List<string>? stored = await _store.ReadAsync(cancellationToken);
        return stored is null
            ? []
            : stored
                .Select(TryParseUri)
                .OfType<Uri>()
                .ToList();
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

    public async Task ReplaceAllAsync(
        IReadOnlyList<Uri> streamUrls,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(streamUrls);
        await _store.WriteAsync(
            streamUrls
                .Select(url => url.AbsoluteUri)
                .Distinct()
                .Take(MaxEntries)
                .ToList(),
            cancellationToken);
    }

    // Corrupt stored values are skipped instead of failing the whole read.
    private static Uri? TryParseUri(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) ? uri : null;
}
