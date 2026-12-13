using System.Text.Json;
using System.Text.Json.Serialization;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Ficheros JSON locales. Compacto y con la (de)serialización fuera
// del hilo que llama (pauta 58): la guía EPG y el matching guardados
// pueden pesar decenas de MB y deserializarlos indentados como string
// en el hilo de UI bloqueaba el arranque; los ficheros pequeños
// (ajustes, favoritos) no notan el cambio y los ya guardados
// indentados se siguen leyendo igual.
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
        catch (JsonException)
        {
            return default;
        }
    }

    public async Task WriteAsync(T value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        string? folder = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
        }

        byte[] json = await Task.Run(
            () => JsonSerializer.SerializeToUtf8Bytes(value, Options),
            cancellationToken);
        await File.WriteAllBytesAsync(_filePath, json, cancellationToken);
    }
}
