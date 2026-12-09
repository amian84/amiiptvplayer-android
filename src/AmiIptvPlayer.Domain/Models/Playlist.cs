namespace AmiIptvPlayer.Domain.Models;

public sealed record Playlist(
    IReadOnlyList<Channel> Channels,
    IReadOnlyList<string> Groups,
    string? EpgUrl);
