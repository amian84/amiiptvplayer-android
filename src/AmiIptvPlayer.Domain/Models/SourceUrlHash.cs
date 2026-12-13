using System.Security.Cryptography;
using System.Text;

namespace AmiIptvPlayer.Domain.Models;

// Identidad de la copia local de una lista sin guardar su URL: las
// URLs de lista pueden llevar credenciales (Xtream o URLs firmadas),
// así que la copia se nombra e identifica por el hash SHA-256 de la
// URL de origen, nunca por la URL.
public static class SourceUrlHash
{
    public static string Compute(Uri sourceUrl)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sourceUrl.AbsoluteUri)));
    }

    // El hash que nombra un fichero es el SHA-256 en hexadecimal (64
    // caracteres): cualquier otra cosa no se usa como nombre, para que
    // un dato corrupto no pueda salir de la carpeta de la caché.
    public static bool IsFileNameSafe(string? hash) =>
        hash is { Length: 64 } && hash.All(Uri.IsHexDigit);
}
