namespace AmiIptvPlayer.Domain.Models;

// Título real de una entrada de la lista (pautas 77 y 79): hay
// entradas sin título, solo con marcadores («() [ES]», «[ES]»,
// «(2024) [ES]», vacío), que la agrupación fundía por clave genérica
// y salían repetidas en Cine. Esas entradas se omiten en canales,
// películas y series: no se muestran. Un título es real si, quitados
// los marcadores de idioma/calidad/año y los paréntesis vacíos, queda
// algo con letras o dígitos que no sea solo un código de episodio.
// Ojo: «[REC]» sí es un título real (queda REC) y «1917» también.
public static class EntryTitle
{
    // Marcadores que por sí solos no son título: idioma, calidad y
    // procedencia típicos de las listas IPTV.
    private static readonly HashSet<string> MarkerTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "ES", "EN", "LAT", "CAST", "VOSE", "VOSTFR", "MULTI", "SUB",
        "HD", "FHD", "UHD", "SD", "HEVC", "4K", "1080P", "720P",
        "1080", "720", "VOD",
    };

    public static bool HasRealTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        foreach ((string token, bool bracketed) in Tokens(title))
        {
            if (IsRealToken(token, bracketed))
            {
                return true;
            }
        }

        return false;
    }

    // Tokens alfanuméricos del título: los paréntesis, corchetes y
    // separadores («-», «|», «:», «·») parten, así «() [ES]» deja
    // solo «ES» y «[REC]» deja «REC».
    private static IEnumerable<(string Token, bool Bracketed)> Tokens(string title)
    {
        int start = -1;
        bool bracketed = false;
        int depth = 0;
        for (int i = 0; i <= title.Length; i++)
        {
            char current = i < title.Length ? title[i] : '\0';
            if (current is '(' or '[' or '{')
            {
                depth++;
            }
            else if (current is ')' or ']' or '}')
            {
                depth = Math.Max(0, depth - 1);
            }

            bool alphanumeric = char.IsLetterOrDigit(current);
            if (alphanumeric && start < 0)
            {
                start = i;
                bracketed = depth > 0;
            }
            else if (!alphanumeric && start >= 0)
            {
                yield return (title[start..i], bracketed);
                start = -1;
            }
        }
    }

    private static bool IsRealToken(string token, bool bracketed)
    {
        if (MarkerTokens.Contains(token))
        {
            return false;
        }

        // Año entre paréntesis («(2024) [ES]»): marcador, no título.
        // Sin paréntesis sí puede ser el título («1917»).
        if (bracketed
            && token.Length == 4
            && token.All(char.IsDigit)
            && int.TryParse(token, out int year)
            && year is >= 1900 and <= 2099)
        {
            return false;
        }

        // Código de episodio suelto («S01E01», «E1»): sin nombre de
        // serie no hay título que mostrar.
        if (IsEpisodeCode(token))
        {
            return false;
        }

        return true;
    }

    private static bool IsEpisodeCode(string token)
    {
        // SxxEyy / TxxEyy
        if (token.Length >= 4
            && (token[0] is 'S' or 's' or 'T' or 't')
            && char.IsDigit(token[1]))
        {
            int i = 1;
            while (i < token.Length && char.IsDigit(token[i]))
            {
                i++;
            }

            if (i < token.Length && (token[i] is 'E' or 'e'))
            {
                i++;
                int digitsStart = i;
                while (i < token.Length && char.IsDigit(token[i]))
                {
                    i++;
                }

                return i == token.Length && i > digitsStart;
            }

            return false;
        }

        // Eyy suelto
        return token.Length >= 2
            && (token[0] is 'E' or 'e')
            && token[1..].All(char.IsDigit);
    }
}
