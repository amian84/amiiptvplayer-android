using System.Globalization;
using System.Text;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Domain.Channels;

// Clave de agrupación de canales repetidos: variantes del mismo canal
// ("La 1 HD 1080", "La 1 HD", "Antena 3 FHD"...) comparten clave y se
// muestran como un solo elemento. Se usa el tvg-id cuando lo hay y no
// está vacío; si no, el nombre base del título. En ambos casos se
// normaliza igual (tildes, mayúsculas, calidad, país, variante), así
// que una variante con tvg-id agrupa con otra sin él cuando el nombre
// base coincide ("LA 1 ES" -> "la1", igual que "La 1 HD" -> "la1").
// El tipo (directo/película/episodio) forma parte de la clave para no
// mezclar un canal con una película del mismo nombre.
public static class ChannelGrouping
{
    private static readonly string[] QualityTokens = ["hd", "fhd", "uhd", "4k", "1080", "720"];

    public static string GroupKey(Channel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        string source = string.IsNullOrWhiteSpace(channel.TvgId) ? channel.Title : channel.TvgId;
        string baseName = BaseName(source);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = NormalizeFallback(source);
        }

        return channel.Kind + ":" + baseName;
    }

    // Nombre base: se quitan las tildes y se parte en tokens por todo lo
    // que no sea letra o dígito; se eliminan el token de país "es" en
    // cualquier posición, los tokens de calidad (hd/fhd/uhd/4k/1080/720),
    // el token "opción" de los sufijos de variante ("opción A"/"opción B")
    // y el "tve" inicial ("TVE LA 1 ES" -> "la1"). Los sufijos de
    // variante sueltos ("A"/"B") se quitan solo al final del título y
    // solo si queda algo más ("Antena 3 A" -> "antena3", "A" -> "a").
    // El token "tv" NO se quita ("ES - Aragón TV" -> "aragontv").
    private static string BaseName(string? value)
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

        var kept = new List<string>(tokens.Count);
        for (int i = 0; i < tokens.Count; i++)
        {
            string current = tokens[i];
            if (current == "es"
                || QualityTokens.Contains(current)
                || current == "opcion"
                || (i == 0 && current == "tve"))
            {
                continue;
            }

            kept.Add(current);
        }

        while (kept.Count > 1 && kept[^1] is "a" or "b")
        {
            kept.RemoveAt(kept.Count - 1);
        }

        return string.Concat(kept);
    }

    // Si el nombre base queda vacío (p. ej. título "HD ES"), se usa el
    // título normalizado tal cual para no agrupar todos los vacíos.
    private static string NormalizeFallback(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : new string(value.Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}
