namespace AmiIptvPlayer.Domain.Models;

public sealed record Channel(
    int Number,
    string Title,
    Uri StreamUrl,
    string? LogoUrl,
    string? Group,
    ContentKind Kind,
    string? TvgId,
    TimeSpan? Duration);
