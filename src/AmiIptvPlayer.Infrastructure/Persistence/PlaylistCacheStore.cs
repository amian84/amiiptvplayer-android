using System.Text.Json;
using System.Text.Json.Serialization;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Caché local de las listas guardadas (pautas 53 y 67): un fichero
// JSON por lista (playlist-cache-<hash de la URL>.json) con el hash de
// la URL de origen, la fecha de carga y la lista parseada. Antes había
// una sola copia (playlist-cache.json, la de la lista activa) y al
// cambiar de lista había que descargar la otra entera, con el servidor
// respondiendo incluso HTTP 429 por exceso de peticiones; ahora cada
// lista guardada conserva su copia y cambiar de lista es instantáneo.
// La copia única antigua se migra sola: la primera vez que se pide la
// copia de su lista, el fichero se renombra al nombre por lista, sin
// perderla; si es de otra lista se deja donde está hasta que se pida
// la suya. Nunca lanza: un fichero corrupto, ilegible o que no se
// puede escribir solo significa que hay que descargar la lista de
// nuevo; la caché nunca puede reventar el arranque ni la carga. Las
// opciones son compactas (sin indentar) porque la lista puede tener
// cientos de miles de canales; el conversor de enums es el mismo que
// el de JsonFileStore para que el formato sea coherente con el resto
// de ficheros locales. Pauta 58: con 165.954 canales el fichero pesa
// decenas de MB; leerlo como string (UTF-16, el doble de memoria) y
// deserializarlo en el hilo que llama (el de UI al arrancar) bloqueaba
// la splash. Ahora se leen los bytes y la (de)serialización, que es
// CPU puro, corre fuera del hilo de UI con Task.Run. El nombre del
// fichero lleva solo el hash de la URL, nunca la URL, que puede llevar
// credenciales.
public sealed class PlaylistCacheStore : IPlaylistCacheStore
{
    private const string LegacyFileName = "playlist-cache.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _folderPath;

    public PlaylistCacheStore(string folderPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        _folderPath = folderPath;
    }

    public async Task<CachedPlaylist?> GetAsync(Uri sourceUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        string path = PathForHash(CachedPlaylist.ComputeSourceUrlHash(sourceUrl));
        CachedPlaylist? cached = await ReadAsync(path, cancellationToken);
        if (cached is not null && cached.Matches(sourceUrl))
        {
            return cached;
        }

        // Migración de la copia única anterior a la pauta 67: si el
        // fichero antiguo es de esta lista, se renombra al nombre por
        // lista y se devuelve tal cual, sin descargar nada. Si es de
        // otra lista, se deja para cuando se pida la suya.
        string legacyPath = Path.Combine(_folderPath, LegacyFileName);
        CachedPlaylist? legacy = await ReadAsync(legacyPath, cancellationToken);
        if (legacy is null || !legacy.Matches(sourceUrl))
        {
            return null;
        }

        try
        {
            File.Move(legacyPath, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Si no se puede renombrar, la copia sigue valiendo esta
            // vez y se volverá a intentar en la próxima carga.
            _ = ex;
        }

        return legacy;
    }

    public async Task SaveAsync(CachedPlaylist cached, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cached);
        if (!IsHashFileNameSafe(cached.SourceUrlHash))
        {
            // Un hash que no sea hexadecimal no puede nombrar un
            // fichero: no se guarda nada, sin lanzar (la caché nunca
            // puede reventar la carga).
            return;
        }

        try
        {
            Directory.CreateDirectory(_folderPath);
            byte[] json = await Task.Run(
                () => JsonSerializer.SerializeToUtf8Bytes(cached, Options),
                cancellationToken);
            await File.WriteAllBytesAsync(PathForHash(cached.SourceUrlHash), json, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = ex;
        }
    }

    public async Task DeleteAsync(Uri sourceUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        DeleteQuietly(PathForHash(CachedPlaylist.ComputeSourceUrlHash(sourceUrl)));

        // La copia única antigua también se borra si era de esta lista:
        // borrar la lista guardada no deja su copia huérfana en disco.
        string legacyPath = Path.Combine(_folderPath, LegacyFileName);
        CachedPlaylist? legacy = await ReadAsync(legacyPath, cancellationToken);
        if (legacy is not null && legacy.Matches(sourceUrl))
        {
            DeleteQuietly(legacyPath);
        }
    }

    private string PathForHash(string sourceUrlHash) =>
        Path.Combine(_folderPath, $"playlist-cache-{sourceUrlHash.ToLowerInvariant()}.json");

    // El hash que nombra el fichero es el SHA-256 en hexadecimal (64
    // caracteres): cualquier otra cosa no se usa como nombre, para que
    // un dato corrupto no pueda salir de la carpeta de la caché.
    private static bool IsHashFileNameSafe(string sourceUrlHash) =>
        sourceUrlHash.Length == 64 && sourceUrlHash.All(Uri.IsHexDigit);

    private static async Task<CachedPlaylist?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] json = await File.ReadAllBytesAsync(path, cancellationToken);
            return await Task.Run(
                () => JsonSerializer.Deserialize<CachedPlaylist>(json, Options),
                cancellationToken);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _ = ex;
            return null;
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = ex;
        }
    }
}
