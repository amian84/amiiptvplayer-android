using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Ficheros JSON locales. Compacto y con la (de)serialización fuera
// del hilo que llama (pauta 58): la guía EPG y el matching guardados
// pueden pesar decenas de MB y deserializarlos indentados como string
// en el hilo de UI bloqueaba el arranque; los ficheros pequeños
// (ajustes, favoritos) no notan el cambio y los ya guardados
// indentados se siguen leyendo igual.
//
// Escritura atómica (temporal + Move) y un semáforo por ruta
// compartido entre instancias: varios almacenes crean un
// JsonFileStore nuevo por llamada sobre el mismo fichero (guía y
// matching EPG por lista), así que el lock tiene que ser por ruta,
// no de instancia, o un read-modify-write concurrente pierde
// actualizaciones y una escritura truncada a mitad deja el JSON
// corrupto. Un JSON corrupto se aparta a «<fichero>.corrupt» y se
// devuelve default: tratarlo como vacío sin apartarlo hacía que el
// siguiente guardado sobrescribiera, p. ej., todas las listas
// guardadas con una sola.
public sealed class JsonFileStore<T>
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _filePath;

    public JsonFileStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public string FilePath => _filePath;

    public async Task<T?> ReadAsync(CancellationToken cancellationToken)
    {
        SemaphoreSlim pathLock = LockFor(_filePath);
        await pathLock.WaitAsync(cancellationToken);
        try
        {
            return await ReadCoreAsync(cancellationToken);
        }
        finally
        {
            pathLock.Release();
        }
    }

    public async Task WriteAsync(T value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        SemaphoreSlim pathLock = LockFor(_filePath);
        await pathLock.WaitAsync(cancellationToken);
        try
        {
            await WriteCoreAsync(value, cancellationToken);
        }
        finally
        {
            pathLock.Release();
        }
    }

    private static SemaphoreSlim LockFor(string filePath) =>
        JsonFilePathLocks.Locks.GetOrAdd(Path.GetFullPath(filePath), static _ => new SemaphoreSlim(1, 1));

    private async Task<T?> ReadCoreAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_filePath))
        {
            return default;
        }

        try
        {
            byte[] json = await File.ReadAllBytesAsync(_filePath, cancellationToken);
            return await Task.Run(
                () => JsonSerializer.Deserialize<T>(json, Options),
                cancellationToken);
        }
        catch (JsonException ex)
        {
            _ = ex;
            QuarantineCorruptFile();
            return default;
        }
    }

    private async Task WriteCoreAsync(T value, CancellationToken cancellationToken)
    {
        string? folder = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
        }

        byte[] json = await Task.Run(
            () => JsonSerializer.SerializeToUtf8Bytes(value, Options),
            cancellationToken);
        string temporaryPath = _filePath + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, json, cancellationToken);
            File.Move(temporaryPath, _filePath, overwrite: true);
        }
        catch (Exception ex)
        {
            _ = ex;
            DeleteQuietly(temporaryPath);
            throw;
        }
    }

    // El fichero corrupto se conserva apartado (sobrescribe el
    // apartado anterior) para poder inspeccionarlo o recuperarlo a
    // mano; si ni eso se puede, se sigue devolviendo default.
    private void QuarantineCorruptFile()
    {
        try
        {
            File.Move(_filePath, _filePath + ".corrupt", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = ex;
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

// Registro de semáforos por ruta, compartido entre todos los
// JsonFileStore<T>: el mismo fichero puede leerse con tipos
// distintos según el almacén y el lock debe ser el mismo.
internal static class JsonFilePathLocks
{
    public static ConcurrentDictionary<string, SemaphoreSlim> Locks { get; } =
        new(StringComparer.OrdinalIgnoreCase);
}
