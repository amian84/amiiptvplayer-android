using System.Security.Cryptography;
using System.Text;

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

    // Hash del conjunto de ids de canal de la guía (pauta 71): el
    // matching persistido se reutiliza si los ids son los mismos,
    // aunque la guía se haya vuelto a descargar (LoadedAt nuevo).
    // Solo ids, nunca la URL de la fuente.
    public string ComputeChannelIdsHash()
    {
        string joined = string.Join(
            "\n",
            ProgrammesByChannel.Keys.OrderBy(id => id, StringComparer.Ordinal));
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(joined));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public bool HasChannel(string channelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        return ProgrammesByChannel.ContainsKey(channelId);
    }
}
