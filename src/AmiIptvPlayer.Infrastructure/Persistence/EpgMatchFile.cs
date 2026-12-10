using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Flat, JSON-friendly shape of the persisted EPG matching: one row per
// resolved playlist channel, plus the playlist and guide it was computed
// for, so a stale set can be detected and regenerated.
public sealed record EpgMatchFile(
    string PlaylistId,
    DateTimeOffset EpgLoadedAt,
    List<EpgChannelMatch> Matches);
