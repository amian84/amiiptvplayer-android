using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Flat, JSON-friendly shape of a cached guide: one row per programme, the
// channel id carried by each programme. EpgGuideStore groups the rows back
// into a dictionary keyed by channel id.
public sealed record EpgGuideFile(
    List<EpgProgramme> Programmes,
    DateTimeOffset LoadedAt);
