using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using AmiIptvParser;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Copia local de las listas guardadas (pautas 53, 67 y 70): un fichero
// por lista (playlist-cache-<hash de la URL>.json) con el JSON que
// exporta el catálogo de AmiIptvParser 1.1.0 —la librería produce y
// consume su JSON; la app decide dónde vive y cuándo se refresca— y un
// fichero pequeño de metadatos (playlist-cache-<hash>.meta.json) con
// el nº de entradas y la fecha, para contar sin cargar el catálogo
// entero. La copia antigua en el formato propio de la app (antes del
// motor común, también la copia única playlist-cache.json anterior a
// la pauta 67) se migra sola al formato de la librería la primera vez
// que se pide la de su lista: se lee, se construye el catálogo con su
// fecha original y se guarda ya en el formato nuevo, sin perder la
// copia ni redescargar la lista (el servidor ya respondió HTTP 429
// alguna vez por descargar de más). Nunca lanza: un fichero corrupto,
// ilegible o que no se puede escribir solo significa que hay que
// descargar la lista de nuevo; la copia nunca puede reventar el
// arranque ni la carga. El nombre del fichero lleva solo el hash de la
// URL, nunca la URL, que puede llevar credenciales.
public sealed class PlaylistCacheStore : IPlaylistCacheStore
{
    private const string LegacySingleFileName = "playlist-cache.json";

    private static readonly JsonSerializerOptions LegacyOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _folderPath;

    public PlaylistCacheStore(string folderPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        _folderPath = folderPath;
    }

    public async Task<PlaylistCatalog?> GetAsync(Uri sourceUrl, PlaylistCatalogOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        ArgumentNullException.ThrowIfNull(options);
        string hash = SourceUrlHash.Compute(sourceUrl);
        PlaylistCatalog? catalog = await ReadCatalogAsync(PathForHash(hash), options, cancellationToken);
        if (catalog is not null)
        {
            return catalog;
        }

        // Migración del formato propio anterior al motor común: si el
        // fichero por lista está en el formato antiguo, o si la copia
        // única antigua es de esta lista, se convierte y se guarda ya
        // en el formato de la librería, con su fecha original.
        LegacyCachedPlaylist? legacy = await ReadLegacyAsync(PathForHash(hash), cancellationToken);
        string legacySinglePath = Path.Combine(_folderPath, LegacySingleFileName);
        bool fromLegacySingle = false;
        if (legacy is null || !Matches(legacy, hash))
        {
            LegacyCachedPlaylist? single = await ReadLegacyAsync(legacySinglePath, cancellationToken);
            if (single is null || !Matches(single, hash))
            {
                return null;
            }

            legacy = single;
            fromLegacySingle = true;
        }

        PlaylistCatalog migrated;
        try
        {
            migrated = ToCatalog(legacy, options);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Forma legacy inesperada: no hay copia aprovechable y
            // toca descargar; nunca se lanza (contrato del almacén).
            _ = ex;
            return null;
        }

        bool saved = await SaveCoreAsync(sourceUrl, migrated, cancellationToken);
        if (saved && fromLegacySingle)
        {
            // La copia única antigua se borra solo tras guardar la
            // migrada: si guardar falla, la antigua sigue ahí para
            // el próximo arranque y no hay que redescargar (HTTP 429).
            DeleteQuietly(legacySinglePath);
        }

        return migrated;
    }

    public async Task SaveAsync(Uri sourceUrl, PlaylistCatalog catalog, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        ArgumentNullException.ThrowIfNull(catalog);
        await SaveCoreAsync(sourceUrl, catalog, cancellationToken);
    }

    private async Task<bool> SaveCoreAsync(Uri sourceUrl, PlaylistCatalog catalog, CancellationToken cancellationToken)
    {
        string hash = SourceUrlHash.Compute(sourceUrl);
        try
        {
            Directory.CreateDirectory(_folderPath);
            string path = PathForHash(hash);
            string temporaryPath = path + ".tmp";
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            {
                await catalog.ExportJsonAsync(stream, cancellationToken);
            }

            File.Move(temporaryPath, path, overwrite: true);
            CacheMetadata metadata = new(catalog.EntryCount, catalog.LoadedAt);
            await File.WriteAllBytesAsync(
                MetadataPathForHash(hash),
                JsonSerializer.SerializeToUtf8Bytes(metadata, LegacyOptions),
                cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            return false;
        }
    }

    public async Task<int?> GetEntryCountAsync(Uri sourceUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        string hash = SourceUrlHash.Compute(sourceUrl);
        CacheMetadata? metadata = await ReadMetadataAsync(hash, cancellationToken);
        if (metadata is not null)
        {
            return metadata.EntryCount;
        }

        // Sin metadatos (copia anterior a este fichero o migración
        // pendiente): se carga la copia una vez —que de paso la migra
        // y deja los metadatos escritos— y se cuenta de ahí.
        PlaylistCatalog? catalog = await GetAsync(sourceUrl, PlaylistCatalogOptions.Default, cancellationToken);
        return catalog?.EntryCount;
    }

    public async Task DeleteAsync(Uri sourceUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        string hash = SourceUrlHash.Compute(sourceUrl);
        DeleteQuietly(PathForHash(hash));
        DeleteQuietly(MetadataPathForHash(hash));

        // La copia única antigua también se borra si era de esta lista:
        // borrar la lista guardada no deja su copia huérfana en disco.
        string legacySinglePath = Path.Combine(_folderPath, LegacySingleFileName);
        LegacyCachedPlaylist? legacy = await ReadLegacyAsync(legacySinglePath, cancellationToken);
        if (legacy is not null && Matches(legacy, hash))
        {
            DeleteQuietly(legacySinglePath);
        }
    }

    private string PathForHash(string sourceUrlHash) =>
        Path.Combine(_folderPath, $"playlist-cache-{sourceUrlHash.ToLowerInvariant()}.json");

    private string MetadataPathForHash(string sourceUrlHash) =>
        Path.Combine(_folderPath, $"playlist-cache-{sourceUrlHash.ToLowerInvariant()}.meta.json");

    private static bool Matches(LegacyCachedPlaylist legacy, string hash) =>
        string.Equals(legacy.SourceUrlHash, hash, StringComparison.OrdinalIgnoreCase);

    // Lee el JSON de la librería con PlaylistLoader: el path del
    // fichero local ya procesado, sin parsear M3U. Un fichero en el
    // formato antiguo o corrupto devuelve null y lo trata la
    // migración / la descarga.
    private static async Task<PlaylistCatalog?> ReadCatalogAsync(
        string path,
        PlaylistCatalogOptions options,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return await PlaylistLoader.LoadJsonFileAsync(path, options, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fichero ilegible (formato antiguo, JSON corrupto, forma
            // inesperada): no hay copia y lo trata la migración o la
            // descarga. La cancelación sí se propaga.
            _ = ex;
            return null;
        }
    }

    private async Task<CacheMetadata?> ReadMetadataAsync(string hash, CancellationToken cancellationToken)
    {
        string path = MetadataPathForHash(hash);
        if (!File.Exists(path) || !File.Exists(PathForHash(hash)))
        {
            return null;
        }

        try
        {
            byte[] json = await File.ReadAllBytesAsync(path, cancellationToken);
            return JsonSerializer.Deserialize<CacheMetadata>(json, LegacyOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _ = ex;
            return null;
        }
    }

    // Formato propio anterior al motor común: hash, fecha y la lista
    // con sus canales. Solo se lee para migrar; ya no se escribe.
    private static async Task<LegacyCachedPlaylist?> ReadLegacyAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] json = await File.ReadAllBytesAsync(path, cancellationToken);
            LegacyCachedPlaylist? legacy = await Task.Run(
                () => JsonSerializer.Deserialize<LegacyCachedPlaylist>(json, LegacyOptions),
                cancellationToken);
            return legacy is { Playlist.Channels: not null }
                && SourceUrlHash.IsFileNameSafe(legacy.SourceUrlHash)
                && legacy.Playlist.Channels.All(channel =>
                    channel is not null
                    && channel.Title is not null
                    && channel.StreamUrl is not null)
                ? legacy
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            return null;
        }
    }

    private static PlaylistCatalog ToCatalog(LegacyCachedPlaylist legacy, PlaylistCatalogOptions options)
    {
        // ReadLegacyAsync ya validó la forma (Playlist y Channels no
        // nulos, canales con título y URL); el compilador no lo ve.
        var entries = legacy.Playlist!.Channels!
            .Select(channel => new PlaylistEntry(
                channel.Number,
                channel.Title,
                channel.StreamUrl,
                channel.TvgId,
                tvgName: null,
                channel.LogoUrl,
                channel.Group,
                channel.Duration,
                MapKind(channel.Kind)))
            .ToImmutableArray();
        return new PlaylistCatalog(new M3uPlaylist(entries, ImmutableDictionary<string, string>.Empty), options, legacy.LoadedAt);
    }

    private static AmiIptvParser.ContentKind MapKind(string? kind) =>
        kind switch
        {
            nameof(AmiIptvParser.ContentKind.Movie) => AmiIptvParser.ContentKind.Movie,
            nameof(AmiIptvParser.ContentKind.Episode) => AmiIptvParser.ContentKind.Episode,
            _ => AmiIptvParser.ContentKind.Live,
        };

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

    private sealed record CacheMetadata(int EntryCount, DateTimeOffset? LoadedAt);

    private sealed record LegacyCachedPlaylist(string SourceUrlHash, DateTimeOffset LoadedAt, LegacyPlaylist? Playlist);

    private sealed record LegacyPlaylist(List<LegacyChannel>? Channels, List<string>? Groups, string? EpgUrl);

    private sealed record LegacyChannel(
        int Number,
        string Title,
        Uri StreamUrl,
        string? LogoUrl,
        string? Group,
        string? Kind,
        string? TvgId,
        TimeSpan? Duration);
}
