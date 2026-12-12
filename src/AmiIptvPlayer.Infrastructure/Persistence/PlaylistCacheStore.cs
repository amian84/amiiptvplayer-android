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
// ficheros locales. Pauta 58: con 165.954 canales el fichero pesa
// decenas de MB; leerlo como string (UTF-16, el doble de memoria) y
// deserializarlo en el hilo que llama (el de UI al arrancar) bloqueaba
// la splash. Ahora se leen los bytes y la (de)serialización, que es
// CPU puro, corre fuera del hilo de UI con Task.Run.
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
            byte[] json = await File.ReadAllBytesAsync(_filePath, cancellationToken);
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

            byte[] json = await Task.Run(
                () => JsonSerializer.SerializeToUtf8Bytes(cached, Options),
                cancellationToken);
            await File.WriteAllBytesAsync(_filePath, json, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = ex;
        }
    }
}
