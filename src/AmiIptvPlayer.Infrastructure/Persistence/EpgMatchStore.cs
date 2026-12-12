using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

public sealed class EpgMatchStore : IEpgMatchStore
{
    private readonly JsonFileStore<EpgMatchFile> _store;

    public EpgMatchStore(JsonFileStore<EpgMatchFile> store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public async Task<EpgMatchSet?> GetAsync(CancellationToken cancellationToken)
    {
        EpgMatchFile? file = await _store.ReadAsync(cancellationToken);
        if (file is null || string.IsNullOrWhiteSpace(file.PlaylistId) || file.Matches.Count == 0)
        {
            return null;
        }

        return new EpgMatchSet(file.PlaylistId, file.EpgLoadedAt, file.Matches, file.SourceHash);
    }

    public Task SaveAsync(EpgMatchSet matches, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(matches);
        var file = new EpgMatchFile(matches.PlaylistId, matches.EpgLoadedAt, matches.Matches.ToList(), matches.SourceHash);
        return _store.WriteAsync(file, cancellationToken);
    }
}
