using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

public interface IPlaylistStore
{
    Task<IReadOnlyList<SavedPlaylist>> GetAllAsync(CancellationToken cancellationToken);

    Task<SavedPlaylist?> GetActiveAsync(CancellationToken cancellationToken);

    Task SaveAsync(SavedPlaylist playlist, CancellationToken cancellationToken);

    Task SetActiveAsync(string id, CancellationToken cancellationToken);

    Task DeleteAsync(string id, CancellationToken cancellationToken);
}
