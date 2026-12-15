using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

public interface IPlaylistStore
{
    Task<IReadOnlyList<SavedPlaylist>> GetAllAsync(CancellationToken cancellationToken);

    Task<SavedPlaylist?> GetActiveAsync(CancellationToken cancellationToken);

    Task SaveAsync(SavedPlaylist playlist, CancellationToken cancellationToken);

    Task SetActiveAsync(string id, CancellationToken cancellationToken);

    Task DeleteAsync(string id, CancellationToken cancellationToken);

    // Sustituye todas las listas y la activa de una vez (importar
    // configuración): la activa solo vale si está entre las listas;
    // si no, ninguna queda activa.
    Task ReplaceAllAsync(
        IReadOnlyList<SavedPlaylist> playlists,
        string? activeId,
        CancellationToken cancellationToken);
}
