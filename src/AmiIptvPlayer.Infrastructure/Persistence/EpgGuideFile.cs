using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Flat, JSON-friendly shape of a cached guide: one row per programme, the
// channel id carried by each programme. EpgGuideStore groups the rows back
// into a dictionary keyed by channel id. SourceHash/SourceHost identify
// the EPG source the guide came from (pauta 60) without storing its URL,
// which can carry credentials; old files without them still load and
// their guide is simply downloaded again from the current source.
public sealed record EpgGuideFile(
    List<EpgProgramme> Programmes,
    DateTimeOffset LoadedAt,
    string? SourceHash = null,
    string? SourceHost = null);
