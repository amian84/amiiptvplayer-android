using System.Security.Cryptography;
using System.Text;

namespace AmiIptvPlayer.Domain.Models;

// Lista guardada en local con su fecha de carga (pauta 53): al arrancar
// se usa esta copia si está vigente en vez de descargar la lista de
// nuevo. La copia se guarda por lista (pauta 67): cada lista guardada
// tiene la suya, así cambiar de lista activa no descarga nada. La URL
// de origen de la lista puede llevar credenciales (Xtream o URLs
// firmadas): aquí solo se guarda su hash, nunca la URL, y el hash es
// también lo que nombra el fichero de la copia en disco.
public sealed record CachedPlaylist(string SourceUrlHash, DateTimeOffset LoadedAt, Playlist Playlist)
{
    public static CachedPlaylist For(Uri sourceUrl, DateTimeOffset loadedAt, Playlist playlist)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        ArgumentNullException.ThrowIfNull(playlist);
        return new CachedPlaylist(ComputeSourceUrlHash(sourceUrl), loadedAt, playlist);
    }

    // Hash SHA-256 de la URL de origen: identifica la copia de una
    // lista sin guardar la URL (que puede llevar credenciales).
    public static string ComputeSourceUrlHash(Uri sourceUrl)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sourceUrl.AbsoluteUri)));
    }

    // ¿Es esta caché la de la lista pedida? Se compara el hash de la URL,
    // no la URL: al activar otra lista, la caché no vale y hay que
    // descargar.
    public bool Matches(Uri sourceUrl)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        return string.Equals(SourceUrlHash, ComputeSourceUrlHash(sourceUrl), StringComparison.Ordinal);
    }
}
