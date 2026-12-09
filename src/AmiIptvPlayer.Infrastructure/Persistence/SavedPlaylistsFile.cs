using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

internal sealed record SavedPlaylistsFile(
    IReadOnlyList<SavedPlaylist> Playlists,
    string? ActiveId);
