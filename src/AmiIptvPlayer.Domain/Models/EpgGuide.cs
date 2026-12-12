namespace AmiIptvPlayer.Domain.Models;

// Guía EPG descargada. SourceHash identifica la URL efectiva de la
// que vino (hash, nunca la URL: puede llevar credenciales) y
// SourceHost es solo el host, para el diagnóstico. Una guía sin hash
// es de antes de la pauta 60 y no se reutiliza: se vuelve a descargar
// de la fuente actual.
public sealed record EpgGuide(
    IReadOnlyDictionary<string, IReadOnlyList<EpgProgramme>> ProgrammesByChannel,
    DateTimeOffset LoadedAt,
    string? SourceHash = null,
    string? SourceHost = null)
{
    public EpgProgramme? GetCurrent(string channelId, DateTimeOffset moment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        return GetProgrammes(channelId).FirstOrDefault(programme => programme.IsLiveAt(moment));
    }

    public IReadOnlyList<EpgProgramme> GetProgrammes(string channelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        return ProgrammesByChannel.TryGetValue(channelId, out IReadOnlyList<EpgProgramme>? programmes)
            ? programmes
            : [];
    }

    public bool HasChannel(string channelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        return ProgrammesByChannel.ContainsKey(channelId);
    }
}
