using System.Text.Json;
using System.Text.Json.Serialization;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Caché local de la lista activa (pauta 53): un solo fichero JSON
// (playlist-cache.json) con el hash de la URL de origen, la fecha de
// carga y la lista parseada. Nunca lanza: un fichero corrupto, ilegible
// o que no se puede escribir solo significa que hay que descargar la
// lista de nuevo; la caché nunca puede reventar el arranque ni la carga.
// Las opciones son compactas (sin indentar) porque la lista puede tener
// cientos de miles de canales; el conversor de enums es el mismo que el
// de JsonFileStore para que el formato sea coherente con el resto de
// ficheros locales.
public sealed class PlaylistCacheStore : IPlaylistCacheStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _filePath;

    public PlaylistCacheStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public async Task<CachedPlaylist?> GetAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_filePath))
        {
            return null;
        }

        try
        {
            string json = await File.ReadAllTextAsync(_filePath, cancellationToken);
            return JsonSerializer.Deserialize<CachedPlaylist>(json, Options);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _ = ex;
            return null;
        }
    }

    public async Task SaveAsync(CachedPlaylist cached, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cached);
        try
        {
            string? folder = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                Directory.CreateDirectory(folder);
            }

            string json = JsonSerializer.Serialize(cached, Options);
            await File.WriteAllTextAsync(_filePath, json, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = ex;
        }
    }
}
