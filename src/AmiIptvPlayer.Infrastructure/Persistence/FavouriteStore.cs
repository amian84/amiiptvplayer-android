using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.Infrastructure.Persistence;

public sealed class FavouriteStore : IFavouriteStore
{
    private readonly JsonFileStore<List<string>> _store;

    public FavouriteStore(JsonFileStore<List<string>> store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public async Task<IReadOnlyList<Uri>> GetAllAsync(CancellationToken cancellationToken)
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
        if (!stored.Contains(streamUrl.AbsoluteUri))
        {
            stored.Add(streamUrl.AbsoluteUri);
            await _store.WriteAsync(stored, cancellationToken);
        }
    }

    public async Task RemoveAsync(Uri streamUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(streamUrl);
        List<string>? stored = await _store.ReadAsync(cancellationToken);
        if (stored is not null && stored.Remove(streamUrl.AbsoluteUri))
        {
            await _store.WriteAsync(stored, cancellationToken);
        }
    }

    public async Task ReplaceAllAsync(
        IReadOnlyList<Uri> streamUrls,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(streamUrls);
        await _store.WriteAsync(
            streamUrls.Select(url => url.AbsoluteUri).Distinct().ToList(),
            cancellationToken);
    }

    // Corrupt stored values are skipped instead of failing the whole read.
    private static Uri? TryParseUri(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) ? uri : null;
}
