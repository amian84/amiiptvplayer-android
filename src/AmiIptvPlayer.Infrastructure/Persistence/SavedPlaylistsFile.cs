using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

public sealed record SavedPlaylistsFile(
    IReadOnlyList<SavedPlaylist> Playlists,
    string? ActiveId);
