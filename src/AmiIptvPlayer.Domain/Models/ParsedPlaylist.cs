namespace AmiIptvPlayer.Domain.Models;

// A parsed M3U playlist in domain types. Infrastructure maps the parser's
// own model to this type, so Application never depends on the parser library.
public sealed record ParsedPlaylist(
    IReadOnlyList<ParsedPlaylistEntry> Entries,
    IReadOnlyList<string> Groups,
    string? EpgUrl);
