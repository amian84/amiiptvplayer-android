using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.Services;

// Matching canal ↔ EPG (decisión de David, revisión PR #3): SOLO por
// tvg-id, exacto o por slug del tvg-id sin sufijo de calidad. Sin
// respaldo por título ni por logo: un canal sin tvg-id, o cuyo tvg-id
// no esté en la guía, no tiene EPG. Extraído de ChannelsViewModel
// para que la regla viva en un solo sitio y se pueda probar sola.
public sealed class EpgMatchingService
{
    // Índices slug -> id calculados una vez por guía (pauta 71).
    private readonly ConditionalWeakTable<EpgGuide, Dictionary<string, string>> _slugIndexes = new();

    // Id del canal EPG que casa con el tvg-id del canal, o null.
    public string? FindEpgChannelId(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        string? tvgId = NormalizeKey(channel.TvgId);
        if (!string.IsNullOrWhiteSpace(tvgId) && guide.HasChannel(tvgId))
        {
            return tvgId;
        }

        Dictionary<string, string> bySlug = _slugIndexes.GetValue(guide, BuildSlugIndex);
        string slug = StripQualitySuffix(SlugKey(channel.TvgId));
        return !string.IsNullOrWhiteSpace(slug) && bySlug.TryGetValue(slug, out string? channelId)
            ? channelId
            : null;
    }

    public IReadOnlyList<EpgProgramme> FindProgrammes(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        string? epgChannelId = FindEpgChannelId(guide, channel);
        return epgChannelId is null ? [] : guide.GetProgrammes(epgChannelId);
    }

    public EpgProgramme? FindCurrentProgramme(EpgGuide guide, Channel channel, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        return FindProgrammes(guide, channel)
            .FirstOrDefault(programme => programme.IsLiveAt(now));
    }

    // Resultado de una pasada de matching + diagnóstico.
    public sealed record MatchingResult(
        Dictionary<string, string> Matches,
        string Report,
        int MatchedCount);

    // Una pasada sobre los canales en directo: matching por tvg-id y
    // registro de diagnóstico. El matching persistido solo se acepta
    // si coincide con lo que resuelve el tvg-id hoy (un matching viejo
    // construido por título no resucita) y las URL duplicadas en lo
    // persistido no rompen nada: gana la primera. Solo se guarda el
    // host de la fuente EPG, nunca la URL.
    public MatchingResult BuildMatchesAndDiagnostics(
        string playlistName,
        IReadOnlyList<Channel> liveChannels,
        EpgGuide? guide,
        EpgMatchSet? saved,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playlistName);
        ArgumentNullException.ThrowIfNull(liveChannels);
        string epgHost = guide?.SourceHost ?? "-";
        int epgChannelCount = guide?.ProgrammesByChannel.Count ?? 0;
        string loadedAt = guide is null
            ? "sin cargar"
            : guide.LoadedAt.ToString("yyyy-MM-dd HH:mm:ss UTC", CultureInfo.InvariantCulture);
        Dictionary<string, string> savedMatches = saved is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : saved.Matches
                .Where(match => match is not null
                    && !string.IsNullOrWhiteSpace(match.StreamUrl)
                    && !string.IsNullOrWhiteSpace(match.EpgChannelId))
                .GroupBy(match => match.StreamUrl, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.First().EpgChannelId,
                    StringComparer.Ordinal);
        var matches = new Dictionary<string, string>(StringComparer.Ordinal);
        var matchedExamples = new List<(Channel Channel, string EpgChannelId)>();
        var unmatchedExamples = new List<Channel>();
        var resolveCache = new Dictionary<string, string?>(StringComparer.Ordinal);
        int matchedCount = 0;
        foreach (Channel channel in liveChannels)
        {
            string cacheKey = channel.TvgId ?? string.Empty;
            if (!resolveCache.TryGetValue(cacheKey, out string? resolved))
            {
                resolved = guide is null ? null : FindEpgChannelId(guide, channel);
                resolveCache[cacheKey] = resolved;
            }

            // Con matching reutilizado manda el guardado solo si es el
            // mismo que resuelve el tvg-id; si no, manda el tvg-id.
            string? epgChannelId = saved is not null
                && savedMatches.TryGetValue(channel.StreamUrl.AbsoluteUri, out string? savedId)
                && string.Equals(savedId, resolved, StringComparison.Ordinal)
                ? savedId
                : resolved;
            if (epgChannelId is null)
            {
                if (unmatchedExamples.Count < 50)
                {
                    unmatchedExamples.Add(channel);
                }
            }
            else
            {
                matchedCount++;
                matches[channel.StreamUrl.AbsoluteUri] = epgChannelId;
                if (matchedExamples.Count < 10)
                {
                    matchedExamples.Add((channel, epgChannelId));
                }
            }
        }

        var report = new StringBuilder();
        report.AppendLine("Registro EPG — Ami IPTV");
        report.Append("Fecha: ").AppendLine(now.ToString("yyyy-MM-dd HH:mm:ss UTC", CultureInfo.InvariantCulture));
        report.Append("Lista: ").AppendLine(playlistName);
        report.Append("EPG host: ").AppendLine(epgHost);
        report.Append("Guía cargada: ").AppendLine(loadedAt);
        report.Append("Canales con EPG: ").AppendLine(epgChannelCount.ToString(CultureInfo.InvariantCulture));
        report.Append("Canales en directo de la lista: ").AppendLine(liveChannels.Count.ToString(CultureInfo.InvariantCulture));
        report.Append("Matching: solo por tvg-id (sin respaldo por título ni logo)").AppendLine();
        report.Append("Con match: ").AppendLine(matchedCount.ToString(CultureInfo.InvariantCulture));
        report.Append("Sin match: ").AppendLine((liveChannels.Count - matchedCount).ToString(CultureInfo.InvariantCulture));
        report.AppendLine();
        report.AppendLine("Ejemplos con match (título | tvg-id | slug tvg-id | canal EPG):");
        foreach ((Channel channel, string epgChannelId) in matchedExamples)
        {
            report.Append("- ").Append(channel.Title).Append(" | ").Append(channel.TvgId ?? "-")
                .Append(" | ").Append(SlugKey(channel.TvgId)).Append(" | ").AppendLine(epgChannelId);
        }

        report.AppendLine();
        report.AppendLine("Sin match (máx. 50) (título | tvg-id | slug tvg-id):");
        foreach (Channel channel in unmatchedExamples)
        {
            report.Append("- ").Append(channel.Title).Append(" | ").Append(channel.TvgId ?? "-")
                .Append(" | ").AppendLine(SlugKey(channel.TvgId));
        }

        return new MatchingResult(matches, report.ToString(), matchedCount);
    }

    private static Dictionary<string, string> BuildSlugIndex(EpgGuide guide)
    {
        var bySlug = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in guide.ProgrammesByChannel.Keys)
        {
            string slug = StripQualitySuffix(SlugKey(key));
            if (!string.IsNullOrWhiteSpace(slug))
            {
                bySlug.TryAdd(slug, key);
            }
        }

        return bySlug;
    }

    // Quita un sufijo de calidad pegado al final del slug
    // ("antena3hd" -> "antena3"). Se mira el sufijo más largo primero.
    private static string StripQualitySuffix(string slug)
    {
        foreach (string suffix in new[] { "fhd", "uhd", "hevc", "4k", "hd", "sd" })
        {
            if (slug.Length > suffix.Length && slug.EndsWith(suffix, StringComparison.Ordinal))
            {
                return slug[..^suffix.Length];
            }
        }

        return slug;
    }

    private static readonly string[] QualityTokens = ["hd", "fhd", "uhd", "4k", "sd", "hevc"];

    private static string? NormalizeKey(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    // Slug por tokens del tvg-id: "La 1 ES" -> "la1"; "Antena 3 HD ES"
    // -> "antena3"; "Antena3.es" -> "antena3". Se quitan las tildes
    // (FormD), se parte en tokens por todo lo que no sea letra o
    // dígito y se eliminan el token "es", los de calidad y el inicial
    // "tve".
    public static string SlugKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string normalized = value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var letters = new StringBuilder(normalized.Length);
        foreach (char character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                letters.Append(character);
            }
        }

        var tokens = new List<string>();
        var token = new StringBuilder();
        foreach (char character in letters.ToString())
        {
            if (char.IsLetterOrDigit(character))
            {
                token.Append(character);
            }
            else if (token.Length > 0)
            {
                tokens.Add(token.ToString());
                token.Clear();
            }
        }

        if (token.Length > 0)
        {
            tokens.Add(token.ToString());
        }

        var slug = new StringBuilder();
        for (int i = 0; i < tokens.Count; i++)
        {
            string current = tokens[i];
            if (current == "es" || QualityTokens.Contains(current) || (i == 0 && current == "tve"))
            {
                continue;
            }

            slug.Append(current);
        }

        return slug.ToString();
    }
}
