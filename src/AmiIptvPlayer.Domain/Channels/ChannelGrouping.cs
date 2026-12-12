using System.Globalization;
using System.Text;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Domain.Channels;

// Clave de agrupación de canales repetidos: variantes del mismo canal
// ("La 1 HD 1080", "La 1 HD", "M+ HD", "M+ SD"...) comparten clave y se
// muestran como un solo elemento. Manda el nombre base del título: el
// tvg-id solo se usa cuando el título no deja un nombre base (p. ej.
// título "HD ES"). El tvg-id está vacío en la inmensa mayoría de la
// lista y a veces es erróneo o distinto por variante ("M+ HD" frente a
// "M+ SD"), así que no puede mandar sobre el título: dos variantes con
// el mismo nombre base y tvg-ids distintos son el mismo canal.
// En ambos casos se normaliza igual (tildes, mayúsculas, calidad,
// país, variante). El tipo (directo/película/episodio) forma parte de
// la clave para no mezclar un canal con una película del mismo nombre,
// y también el grupo (group-title, pauta 56): sin él, el mismo canal
// repetido en grupos distintos (p. ej. "AXN HD" en el grupo nacional y
// en uno regional) se fundía en un solo elemento con once variantes
// indistinguibles, y al elegir una podía salir el stream de otro
// grupo/región. Con el grupo en la clave, cada grupo tiene su propio
// elemento y su selector solo ofrece variantes de ese grupo.
public static class ChannelGrouping
{
    private static readonly string[] QualityTokens = ["hd", "fhd", "uhd", "4k", "1080", "720", "sd", "hevc"];

    // Nombres base demasiado genéricos para agrupar por ellos (pauta
    // 56): "TV HD" y "TV SD" de canales distintos no deben fundirse
    // solo porque al quitar la calidad queda "tv". Con estos nombres
    // (y con una sola letra suelta, p. ej. "M HD") se usa el título
    // completo normalizado, calidad incluida, así que solo agrupan
    // los títulos realmente idénticos. "M+" no cae aquí: el "+" se
    // conserva en el nombre base ("m+") y lo distingue de un "M" a
    // secas, y sus variantes de calidad siguen agrupando.
    private static readonly string[] GenericBaseNames = ["tv", "canal", "channel", "live", "directo"];

    public static string GroupKey(Channel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        string baseName = BaseName(channel.Title);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = BaseName(channel.TvgId);
        }

        if (string.IsNullOrWhiteSpace(baseName) || IsTooGeneric(baseName))
        {
            baseName = NormalizeFallback(string.IsNullOrWhiteSpace(channel.Title) ? channel.TvgId : channel.Title);
        }

        return channel.Kind + ":" + NormalizeGroup(channel.Group) + ":" + baseName;
    }

    // Etiquetas del selector de variantes, una por variante y en el
    // mismo orden (pauta 56). El ActionSheet devuelve la etiqueta
    // elegida como texto, así que las etiquetas tienen que ser únicas:
    // antes se mostraba el título tal cual y, con títulos repetidos
    // ("AXN HD", "AXN HD"...), la elección se resolvía siempre a la
    // primera variante con ese título, tocaras la que tocaras. Si el
    // título se repite se añade el grupo entre paréntesis, y si aun
    // así se repite (mismo título y mismo grupo) se numeran todas las
    // repeticiones ("AXN HD (Spain) (1)", "AXN HD (Spain) (2)") para
    // que cada entrada del selector sea distinguible y elegible.
    public static IReadOnlyList<string> VariantLabels(IReadOnlyList<Channel> variants)
    {
        ArgumentNullException.ThrowIfNull(variants);
        var titleCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (Channel variant in variants)
        {
            string title = DisplayTitle(variant);
            titleCounts[title] = titleCounts.GetValueOrDefault(title) + 1;
        }

        var labels = new List<string>(variants.Count);
        foreach (Channel variant in variants)
        {
            string title = DisplayTitle(variant);
            string label = title;
            if (titleCounts[title] > 1 && !string.IsNullOrWhiteSpace(variant.Group))
            {
                label = title + " (" + variant.Group.Trim() + ")";
            }

            labels.Add(label);
        }

        var labelCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string label in labels)
        {
            labelCounts[label] = labelCounts.GetValueOrDefault(label) + 1;
        }

        var occurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < labels.Count; i++)
        {
            string label = labels[i];
            if (labelCounts[label] > 1)
            {
                int occurrence = occurrences.GetValueOrDefault(label) + 1;
                occurrences[label] = occurrence;
                label = label + " (" + occurrence.ToString(CultureInfo.InvariantCulture) + ")";
            }

            // Un título real podría coincidir con una etiqueta ya
            // generada ("AXN HD (Spain) (1)"): se desambigua con un
            // sufijo más hasta que la etiqueta sea única.
            string unique = label;
            int extra = 2;
            while (!used.Add(unique))
            {
                unique = label + " (" + extra.ToString(CultureInfo.InvariantCulture) + ")";
                extra++;
            }

            labels[i] = unique;
        }

        return labels;
    }

    private static string DisplayTitle(Channel channel) =>
        string.IsNullOrWhiteSpace(channel.Title) ? "Sin título" : channel.Title.Trim();

    private static bool IsTooGeneric(string baseName) =>
        GenericBaseNames.Contains(baseName)
        || (baseName.Length == 1 && !char.IsDigit(baseName[0]));

    // Grupo normalizado para la clave: minúsculas, sin tildes y tokens
    // unidos con "-", pero SIN quitar tokens de calidad ni de país:
    // "España HD" y "España" son grupos distintos de la lista y no
    // deben fundirse. Solo se igualan diferencias de caja, tildes,
    // espacios y puntuación ("ESPAÑA" = "Espana"). Sin grupo, cadena
    // vacía: los canales sin grupo agrupan entre ellos.
    private static string NormalizeGroup(string? group) =>
        string.Join("-", Tokens(group));

    // Nombre base: se quitan las tildes y se parte en tokens por todo lo
    // que no sea letra o dígito (el "+" se conserva pegado, "M+" ->
    // "m+"); se eliminan el token de país "es" en cualquier posición,
    // los tokens de calidad (hd/fhd/uhd/4k/1080/720/sd/hevc), el token
    // "opción" de los sufijos de variante ("opción A"/"opción B") y el
    // "tve" inicial ("TVE LA 1 ES" -> "la1"). Los sufijos de variante
    // sueltos ("A"/"B") se quitan solo al final del título y solo si
    // queda algo más ("Antena 3 A" -> "antena3", "A" -> "a"). El token
    // "tv" NO se quita ("ES - Aragón TV" -> "aragontv").
    private static string BaseName(string? value)
    {
        List<string> tokens = Tokens(value);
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

    // Tokens normalizados: minúsculas, sin tildes, partidos por todo lo
    // que no sea letra o dígito. El "+" se conserva como parte del
    // token ("M+" -> "m+", "M + HD" -> "m", "+", "hd") porque es lo
    // que distingue "M+" de un "M" genérico.
    private static List<string> Tokens(string? value)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(value))
        {
            return tokens;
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

        var token = new StringBuilder();
        foreach (char character in letters.ToString())
        {
            if (char.IsLetterOrDigit(character) || character == '+')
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

        return tokens;
    }

    // Si el nombre base queda vacío (p. ej. título "HD ES") o es
    // demasiado genérico, se usa el título normalizado tal cual, con
    // la calidad y el "+" incluidos, para no agrupar todos los vacíos
    // ni los genéricos entre sí.
    private static string NormalizeFallback(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : new string(value.Trim().ToLowerInvariant().Where(character => char.IsLetterOrDigit(character) || character == '+').ToArray());
}
