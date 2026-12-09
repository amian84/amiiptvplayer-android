using System.Text.Json;
using System.Text.Json.Serialization;

namespace AmiIptvPlayer.Infrastructure.Persistence;

internal sealed class JsonFileStore<T>
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _filePath;

    public JsonFileStore(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AmiIptvPlayer");
        _filePath = Path.Combine(folder, fileName);
    }

    public async Task<T?> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_filePath))
        {
            return default;
        }

        try
        {
            string json = await File.ReadAllTextAsync(_filePath, cancellationToken);
            return JsonSerializer.Deserialize<T>(json, Options);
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

        string json = JsonSerializer.Serialize(value, Options);
        await File.WriteAllTextAsync(_filePath, json, cancellationToken);
    }
}
