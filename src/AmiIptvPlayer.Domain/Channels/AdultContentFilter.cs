using System.Globalization;
using System.Text;

namespace AmiIptvPlayer.Domain.Channels;

/// <summary>
/// Detector de grupos de contenido para adultos. La lista de palabras vive
/// en un único sitio para poder ampliarla. La comparación quita tildes y
/// mayúsculas y casa por token completo, para que «SEXTO» no case con
/// «sexo» y «CINE PELÍCULAS XXX» sí case con «xxx».
/// </summary>
public static class AdultContentFilter
{
    public static IReadOnlyList<string> Words { get; } =
    [
        "xxx",
        "adulto",
        "adultos",
        "porno",
        "erotico",
        "sexo",
        "sexual",
        "pornografico",
        "pornografica",
    ];

    public static bool IsAdultGroup(string? groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName))
        {
            return false;
        }

        string normalized = RemoveDiacritics(groupName.ToLowerInvariant());
        return Tokenize(normalized).Any(static token =>
            Words.Contains(token, StringComparer.Ordinal) || token.Contains("xxx", StringComparison.Ordinal));
    }

    private static IEnumerable<string> Tokenize(string value)
    {
        int start = -1;
        for (int i = 0; i < value.Length; i++)
        {
            if (char.IsLetterOrDigit(value[i]))
            {
                if (start < 0)
                {
                    start = i;
                }
            }
            else if (start >= 0)
            {
                yield return value[start..i];
                start = -1;
            }
        }

        if (start >= 0)
        {
            yield return value[start..];
        }
    }

    private static string RemoveDiacritics(string value)
    {
        string decomposed = value.Normalize(NormalizationForm.FormD);
        return string.Concat(decomposed.Where(static c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
    }
}
