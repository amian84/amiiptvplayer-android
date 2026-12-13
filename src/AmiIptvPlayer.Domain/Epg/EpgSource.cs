using System.Security.Cryptography;
using System.Text;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Domain.Epg;

// Identidad y derivación de la fuente EPG (pautas 60 y 69). La URL por
// defecto se monta desde la URL de la lista: mismo esquema,
// host y puerto, ruta xmltv.php y los datos de acceso username y
// password de la query de la lista (formato Xtream Codes). Esa URL
// lleva credenciales: nunca se registra ni se muestra; para saber si
// una guía cacheada viene de la fuente actual solo se guarda su hash.
public static class EpgSource
{
    public static string? DeriveDefaultUrl(Uri? playlistUrl)
    {
        if (playlistUrl is null
            || !playlistUrl.IsAbsoluteUri
            || (playlistUrl.Scheme != Uri.UriSchemeHttp && playlistUrl.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(playlistUrl.Host))
        {
            return null;
        }

        string? username = null;
        string? password = null;
        foreach (string pair in playlistUrl.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = pair.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            string key = Uri.UnescapeDataString(pair[..separator]);
            string rawValue = pair[(separator + 1)..];
            if (string.IsNullOrWhiteSpace(Uri.UnescapeDataString(rawValue)))
            {
                continue;
            }

            // El valor se conserva tal cual viene en la query, sin
            // decodificar ni volver a codificar: las credenciales ya
            // codificadas deben llegar al servidor exactamente igual.
            if (username is null && string.Equals(key, "username", StringComparison.OrdinalIgnoreCase))
            {
                username = rawValue;
            }
            else if (password is null && string.Equals(key, "password", StringComparison.OrdinalIgnoreCase))
            {
                password = rawValue;
            }
        }

        if (username is null || password is null)
        {
            return null;
        }

        string host = playlistUrl.Host.Contains(':', StringComparison.Ordinal)
            && !playlistUrl.Host.StartsWith('[')
            ? $"[{playlistUrl.Host}]"
            : playlistUrl.Host;
        string port = playlistUrl.IsDefaultPort
            ? string.Empty
            : $":{playlistUrl.Port}";
        return $"{playlistUrl.Scheme}://{host}{port}/xmltv.php?username={username}&password={password}";
    }

    // Modo de EPG configurado para una lista (pauta 69): el suyo, o
    // «por defecto» si la lista es de antes de la pauta y la migración
    // aún no lo ha rellenado.
    public static EpgSourceMode ModeFor(SavedPlaylist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        return playlist.EpgMode ?? EpgSourceMode.Default;
    }

    // URL custom de EPG configurada para una lista (pauta 69), o null
    // si no tiene. Se conserva aunque el modo sea «por defecto», para
    // cuando se vuelva a custom.
    public static string? CustomUrlFor(SavedPlaylist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        return string.IsNullOrWhiteSpace(playlist.EpgCustomUrl) ? null : playlist.EpgCustomUrl.Trim();
    }

    // Hash SHA-256 de la URL efectiva de la EPG. Identifica la fuente
    // de una guía cacheada sin guardar la URL, que puede llevar
    // credenciales.
    public static string ComputeSourceHash(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(url.Trim()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
