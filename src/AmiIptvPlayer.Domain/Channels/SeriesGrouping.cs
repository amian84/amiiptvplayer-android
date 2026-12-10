using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Domain.Channels;

// Agrupación de episodios por serie: un único elemento por título base
// ("Sausage Party: Foodtopia (2024) S01E03" y "... S01E04" son la misma
// serie), con sus temporadas (del Sxx del título) y sus episodios en
// orden. Solo datos del M3U, sin TMDB. Funciones puras y testeables.
public static partial class SeriesGrouping
{
    // Palabras de calidad/idioma/país que se quitan del final del título
    // ("Queen of the South - English", "Elite FHD", "Show S01E01 ES").
    // Solo al final: "en" o "es" dentro del título no se tocan.
    private static readonly string[] TrailingNoiseWords =
    [
        "hd", "fhd", "uhd", "4k", "sd", "hevc",
        "1080p", "720p", "1080", "720",
        "english", "spanish", "castellano", "latino", "vostfr", "multi", "sub",
        "es",
    ];

    // Título base para mostrar: se quitan el año entre paréntesis, los
    // grupos entre corchetes, el código SxxEyy (o Sxx solo) y las palabras
    // de calidad/idioma/país del final, además de los separadores que
    // quedan sueltos (" - ", ":"). Se conserva el resto tal cual, con su
    // capitalización ("Sausage Party: Foodtopia (2024) S01E03" ->
    // "Sausage Party: Foodtopia").
    public static string BaseTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        string cleaned = BracketPattern().Replace(title.Trim(), string.Empty);
        cleaned = YearPattern().Replace(cleaned, string.Empty);
        cleaned = SeasonEpisodePattern().Replace(cleaned, string.Empty);
        cleaned = SeasonOnlyPattern().Replace(cleaned, string.Empty);
        cleaned = StripTrailingNoise(cleaned);
        cleaned = WhitespacePattern().Replace(cleaned, " ").Trim();
        cleaned = cleaned.Trim(' ', '-', ':', '·', '|', '.');
        return WhitespacePattern().Replace(cleaned, " ").Trim();
    }

    // Temporada del episodio, del Sxx del título ("S04E02" -> 4,
    // "Show S02" -> 2). Null si el título no trae código de temporada.
    public static int? SeasonNumber(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        Match match = SeasonEpisodePattern().Match(title);
        if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int season))
        {
            return season;
        }

        match = SeasonOnlyPattern().Match(title);
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out season)
            ? season
            : null;
    }

    // Episodio dentro de la temporada, del Eyy del título ("S04E02" ->
    // 2). Null si el título no trae código SxxEyy.
    public static int? EpisodeNumber(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        Match match = SeasonEpisodePattern().Match(title);
        return match.Success && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int episode)
            ? episode
            : null;
    }

    // Agrupa los episodios por título base, en el orden en que aparece
    // cada serie en la lista. Dentro de cada serie, las temporadas van en
    // orden ascendente y los episodios sin SxxEyy van a una temporada
    // "Sin temporada" al final; dentro de cada temporada, los episodios
    // van por número de episodio y luego por título. La carátula de la
    // serie es la del primer episodio que la trae.
    public static IReadOnlyList<SeriesGroup> GroupEpisodes(IEnumerable<Channel> episodes)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        var groups = new Dictionary<string, List<Channel>>(StringComparer.Ordinal);
        var order = new List<string>();
        var displayTitles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Channel episode in episodes.Where(channel => channel.Kind is ContentKind.Episode))
        {
            string key = GroupKey(episode.Title);
            if (!groups.TryGetValue(key, out List<Channel>? group))
            {
                group = [];
                groups[key] = group;
                order.Add(key);
                displayTitles[key] = BaseTitle(episode.Title);
            }

            group.Add(episode);
        }

        var result = new List<SeriesGroup>(order.Count);
        foreach (string key in order)
        {
            List<Channel> group = groups[key];
            string displayTitle = displayTitles[key];
            if (string.IsNullOrWhiteSpace(displayTitle))
            {
                displayTitle = group[0].Title;
            }

            string? logoUrl = group.Select(channel => channel.LogoUrl).FirstOrDefault(logo => !string.IsNullOrWhiteSpace(logo));
            result.Add(new SeriesGroup(key, displayTitle, logoUrl, BuildSeasons(group)));
        }

        return result;
    }

    private static List<SeriesSeason> BuildSeasons(List<Channel> episodes)
    {
        var bySeason = new Dictionary<int, List<Channel>>();
        var seasonOrder = new List<int>();
        List<Channel>? seasonless = null;
        foreach (Channel episode in episodes)
        {
            int? season = SeasonNumber(episode.Title);
            if (season is null)
            {
                seasonless ??= [];
                seasonless.Add(episode);
                continue;
            }

            if (!bySeason.TryGetValue(season.Value, out List<Channel>? seasonEpisodes))
            {
                seasonEpisodes = [];
                bySeason[season.Value] = seasonEpisodes;
                seasonOrder.Add(season.Value);
            }

            seasonEpisodes.Add(episode);
        }

        var seasons = new List<SeriesSeason>(seasonOrder.Count + (seasonless is null ? 0 : 1));
        foreach (int season in seasonOrder.OrderBy(number => number))
        {
            seasons.Add(new SeriesSeason(season, $"Temporada {season}", SortEpisodes(bySeason[season])));
        }

        if (seasonless is not null)
        {
            seasons.Add(new SeriesSeason(null, "Sin temporada", SortEpisodes(seasonless)));
        }

        return seasons;
    }

    // Episodios de una temporada por número de episodio y luego por
    // título; los que no traen Eyy van al final.
    private static List<Channel> SortEpisodes(List<Channel> episodes)
    {
        episodes.Sort(static (left, right) =>
        {
            int byEpisode = (EpisodeNumber(left.Title) ?? int.MaxValue).CompareTo(EpisodeNumber(right.Title) ?? int.MaxValue);
            return byEpisode != 0
                ? byEpisode
                : string.Compare(left.Title, right.Title, StringComparison.OrdinalIgnoreCase);
        });
        return episodes;
    }

    // Clave de agrupación: el título base normalizado (sin tildes, sin
    // mayúsculas, solo letras y dígitos). Si el título base queda vacío,
    // se usa el título tal cual para no agrupar todos los vacíos.
    private static string GroupKey(string? title)
    {
        string key = NormalizeKey(BaseTitle(title));
        if (!string.IsNullOrWhiteSpace(key))
        {
            return key;
        }

        key = NormalizeKey(title);
        return string.IsNullOrWhiteSpace(key) ? "sin-titulo" : key;
    }

    private static string NormalizeKey(string? value)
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

        return new string(letters.ToString().Where(char.IsLetterOrDigit).ToArray());
    }

    // Quita en bucle las palabras de ruido y los separadores del final
    // del título ("Show FHD ES" -> "Show", "Show - English" -> "Show").
    private static string StripTrailingNoise(string value)
    {
        string cleaned = value.Trim();
        while (true)
        {
            string trimmed = cleaned.TrimEnd(' ', '-', ':', '·', '|', '.');
            int lastSpace = trimmed.LastIndexOfAny([' ', '-', ':', '·', '|', '.']);
            string lastWord = lastSpace < 0 ? trimmed : trimmed[(lastSpace + 1)..];
            if (lastWord.Length == 0 || !TrailingNoiseWords.Contains(lastWord, StringComparer.OrdinalIgnoreCase))
            {
                return trimmed;
            }

            cleaned = lastSpace < 0 ? string.Empty : trimmed[..lastSpace];
        }
    }

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex BracketPattern();

    [GeneratedRegex(@"\((?:19|20)\d{2}\)")]
    private static partial Regex YearPattern();

    [GeneratedRegex(@"S(\d{1,2})E(\d{1,3})", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonEpisodePattern();

    [GeneratedRegex(@"S(\d{1,2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonOnlyPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();
}
