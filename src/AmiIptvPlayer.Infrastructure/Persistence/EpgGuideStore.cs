using System.Security.Cryptography;
using System.Text;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Copia local de la guía EPG por lista (pauta 69): un fichero por
// lista guardada (epg-<hash del id>.json en la carpeta local), igual
// que la copia de la lista, para que cambiar de lista activa use la
// guía de esa lista sin redescargar ni mezclar guías. La guía única
// anterior (epg.json) queda como legacy: el servicio la aprovecha si
// es de la fuente de la lista que la pide y la migra a su copia.
public sealed class EpgGuideStore : IEpgGuideStore
{
    private readonly string _folderPath;
    private readonly JsonFileStore<EpgGuideFile> _legacyStore;

    public EpgGuideStore(string folderPath, JsonFileStore<EpgGuideFile> legacyStore)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        ArgumentNullException.ThrowIfNull(legacyStore);
        _folderPath = folderPath;
        _legacyStore = legacyStore;
    }

    // Constructor anterior a la pauta 69 (tests y servicios creados a
    // mano): un solo fichero hace de copia de cualquier lista y de
    // legacy a la vez.
    public EpgGuideStore(JsonFileStore<EpgGuideFile> store)
        : this(Path.GetDirectoryName(store.FilePath) ?? ".", store)
    {
    }

    public async Task<EpgGuide?> GetAsync(string playlistId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playlistId);
        return ToGuide(await StoreFor(playlistId).ReadAsync(cancellationToken));
    }

    public Task SaveAsync(string playlistId, EpgGuide guide, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playlistId);
        ArgumentNullException.ThrowIfNull(guide);
        return StoreFor(playlistId).WriteAsync(ToFile(guide), cancellationToken);
    }

    public Task ClearAsync(string playlistId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playlistId);
        return StoreFor(playlistId).WriteAsync(new EpgGuideFile([], DateTimeOffset.MinValue), cancellationToken);
    }

    public Task DeleteAsync(string playlistId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playlistId);
        DeleteQuietly(PathFor(playlistId));
        return Task.CompletedTask;
    }

    public async Task<EpgGuide?> GetLegacyAsync(CancellationToken cancellationToken) =>
        ToGuide(await _legacyStore.ReadAsync(cancellationToken));

    public Task ClearLegacyAsync(CancellationToken cancellationToken) =>
        _legacyStore.WriteAsync(new EpgGuideFile([], DateTimeOffset.MinValue), cancellationToken);

    private JsonFileStore<EpgGuideFile> StoreFor(string playlistId) => new(PathFor(playlistId));

    // El id de la lista es un Guid, pero el fichero se nombra por su
    // hash: así ningún id raro puede salir de la carpeta local.
    private string PathFor(string playlistId) =>
        Path.Combine(_folderPath, $"epg-{HashOf(playlistId)}.json");

    internal static string HashOf(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static EpgGuide? ToGuide(EpgGuideFile? file)
    {
        if (file is null)
        {
            return null;
        }

        // Una guía descargada legítimamente vacía (0 programas, con
        // su hash de fuente) es una copia válida: devolver null
        // forzaba redescargarla en cada arranque. El fichero vaciado
        // por ClearAsync/ClearLegacyAsync (sin hash, fecha mínima)
        // sigue sin valer. Colección o entradas nulas de un JSON con
        // forma corrupta se normalizan en vez de reventar.
        var programmes = (file.Programmes ?? [])
            .Where(programme => programme is not null && programme.ChannelId is not null)
            .ToList();
        if (programmes.Count == 0
            && file.SourceHash is null
            && file.LoadedAt == DateTimeOffset.MinValue)
        {
            return null;
        }

        var byChannel = programmes
            .GroupBy(programme => programme.ChannelId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<EpgProgramme>)group.OrderBy(programme => programme.Start).ToList());
        return new EpgGuide(byChannel, file.LoadedAt, file.SourceHash, file.SourceHost);
    }

    private static EpgGuideFile ToFile(EpgGuide guide) =>
        new(
            guide.ProgrammesByChannel.Values
                .SelectMany(programmes => programmes)
                .OrderBy(programme => programme.Start)
                .ToList(),
            guide.LoadedAt,
            guide.SourceHash,
            guide.SourceHost);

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
