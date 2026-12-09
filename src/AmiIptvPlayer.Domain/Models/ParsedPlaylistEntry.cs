namespace AmiIptvPlayer.Domain.Models;

// One entry of a parsed M3U playlist, as produced by the playlist parser.
// The stream URL may be relative to the playlist URL; PlaylistService
// resolves it against the playlist URI when mapping to Channel.
public sealed record ParsedPlaylistEntry(
    int Number,
    string Title,
    Uri Url,
    string? LogoUrl,
    string? Group,
    ContentKind Kind,
    string? TvgId,
    TimeSpan? Duration);
