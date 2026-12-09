namespace AmiIptvPlayer.Domain.Models;

public sealed record EpgGuide(
    IReadOnlyDictionary<string, IReadOnlyList<EpgProgramme>> ProgrammesByChannel,
    DateTimeOffset LoadedAt)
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
