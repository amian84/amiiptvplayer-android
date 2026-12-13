using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Flat, JSON-friendly shape of the persisted EPG matching: one row per
// resolved playlist channel, plus the playlist, guide and EPG source
// (SourceHash, pauta 60) it was computed for, so a stale set can be
// detected and regenerated. Old files without the hash still load.
public sealed record EpgMatchFile(
    string PlaylistId,
    DateTimeOffset EpgLoadedAt,
    List<EpgChannelMatch> Matches,
    string? SourceHash = null,
    string? ChannelIdsHash = null);
