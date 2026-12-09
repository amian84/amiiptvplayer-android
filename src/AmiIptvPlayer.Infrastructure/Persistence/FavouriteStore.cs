using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.Infrastructure.Persistence;

public sealed class FavouriteStore : IFavouriteStore
{
    private readonly JsonFileStore<List<string>> _store;

    public FavouriteStore()
    {
        _store = new JsonFileStore<List<string>>("favourites.json");
    }

    public async Task<IReadOnlyList<Uri>> GetAllAsync(CancellationToken cancellationToken)
    {
        List<string>? stored = await _store.ReadAsync(cancellationToken);
        return stored is null
            ? []
            : stored.Select(value => new Uri(value)).ToList();
    }

    public async Task<bool> IsFavouriteAsync(Uri streamUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(streamUrl);
        List<string>? stored = await _store.ReadAsync(cancellationToken);
        return stored is not null && stored.Contains(streamUrl.AbsoluteUri);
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
}
