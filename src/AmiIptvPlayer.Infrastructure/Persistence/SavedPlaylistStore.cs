using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

public sealed class SavedPlaylistStore : IPlaylistStore
{
    private readonly JsonFileStore<SavedPlaylistsFile> _store;
    private readonly TimeProvider _timeProvider;

    public SavedPlaylistStore(TimeProvider timeProvider, JsonFileStore<SavedPlaylistsFile> store)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(store);
        _timeProvider = timeProvider;
        _store = store;
    }

    public async Task<IReadOnlyList<SavedPlaylist>> GetAllAsync(CancellationToken cancellationToken)
    {
        SavedPlaylistsFile? file = await _store.ReadAsync(cancellationToken);
        return file?.Playlists ?? [];
    }

    public async Task<SavedPlaylist?> GetActiveAsync(CancellationToken cancellationToken)
    {
        SavedPlaylistsFile? file = await _store.ReadAsync(cancellationToken);
        return file is null || file.ActiveId is null
            ? null
            : file.Playlists.FirstOrDefault(p => p.Id == file.ActiveId);
    }

    public async Task SaveAsync(SavedPlaylist playlist, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        SavedPlaylistsFile file = await _store.ReadAsync(cancellationToken)
            ?? new SavedPlaylistsFile([], null);

        SavedPlaylist stamped = playlist with { LastUpdatedUtc = _timeProvider.GetUtcNow() };
        var playlists = file.Playlists.ToList();
        int index = playlists.FindIndex(p => p.Id == stamped.Id);
        if (index >= 0)
        {
            playlists[index] = stamped;
        }
        else
        {
            playlists.Add(stamped);
        }

        string? activeId = file.ActiveId ?? stamped.Id;
        await _store.WriteAsync(new SavedPlaylistsFile(playlists, activeId), cancellationToken);
    }

    public async Task SetActiveAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        SavedPlaylistsFile? file = await _store.ReadAsync(cancellationToken);
        if (file is null || file.Playlists.All(p => p.Id != id))
        {
            return;
        }

        await _store.WriteAsync(file with { ActiveId = id }, cancellationToken);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        SavedPlaylistsFile? file = await _store.ReadAsync(cancellationToken);
        if (file is null)
        {
            return;
        }

        var playlists = file.Playlists
            .Where(p => p.Id != id)
            .ToList();
        string? activeId = file.ActiveId == id ? null : file.ActiveId;
        await _store.WriteAsync(new SavedPlaylistsFile(playlists, activeId), cancellationToken);
    }
}
