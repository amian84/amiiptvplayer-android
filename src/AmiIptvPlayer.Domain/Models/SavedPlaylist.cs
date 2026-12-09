namespace AmiIptvPlayer.Domain.Models;

public sealed record SavedPlaylist(
    string Id,
    string Name,
    Uri Url,
    string UserAgent,
    int TimeoutSeconds,
    bool RefreshOnStart,
    DateTimeOffset? LastUpdatedUtc);
