using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Matching canal -> canal EPG guardado en local, por lista (pauta 69):
// un fichero por lista guardada (epg-matches-<hash del id>.json),
// igual que la copia de la guía. El matching único anterior
// (epg-matches.json) se migra solo a la lista que lo calculó —lleva su
// PlaylistId dentro— la primera vez que se pide el de esa lista.
public sealed class EpgMatchStore : IEpgMatchStore
{
    private readonly string _folderPath;
    private readonly JsonFileStore<EpgMatchFile> _legacyStore;

    public EpgMatchStore(string folderPath, JsonFileStore<EpgMatchFile> legacyStore)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        ArgumentNullException.ThrowIfNull(legacyStore);
        _folderPath = folderPath;
        _legacyStore = legacyStore;
    }

    // Constructor anterior a la pauta 69 (tests y servicios creados a
    // mano): un solo fichero hace de copia de cualquier lista y de
    // legacy a la vez.
    public EpgMatchStore(JsonFileStore<EpgMatchFile> store)
        : this(Path.GetDirectoryName(store.FilePath) ?? ".", store)
    {
    }

    public async Task<EpgMatchSet?> GetAsync(string playlistId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playlistId);
        EpgMatchSet? matches = ToMatchSet(await StoreFor(playlistId).ReadAsync(cancellationToken));
        if (matches is not null && matches.PlaylistId == playlistId)
        {
            return matches;
        }

        // Migración del matching único anterior: solo vale para la
        // lista que lo calculó; al migrarlo se guarda ya en el fichero
        // de esa lista y el único se vacía para no mezclar listas.
        EpgMatchSet? legacy = ToMatchSet(await _legacyStore.ReadAsync(cancellationToken));
        if (legacy is null || legacy.PlaylistId != playlistId)
        {
            return null;
        }

        await SaveAsync(legacy, cancellationToken);
        await _legacyStore.WriteAsync(new EpgMatchFile(string.Empty, DateTimeOffset.MinValue, []), cancellationToken);
        return legacy;
    }

    public Task SaveAsync(EpgMatchSet matches, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(matches);
        var file = new EpgMatchFile(
            matches.PlaylistId,
            matches.EpgLoadedAt,
            matches.Matches.ToList(),
            matches.SourceHash,
            matches.ChannelIdsHash);
        return StoreFor(matches.PlaylistId).WriteAsync(file, cancellationToken);
    }

    public Task DeleteAsync(string playlistId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playlistId);
        try
        {
            File.Delete(PathFor(playlistId));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = ex;
        }

        return Task.CompletedTask;
    }

    private JsonFileStore<EpgMatchFile> StoreFor(string playlistId) => new(PathFor(playlistId));

    private string PathFor(string playlistId) =>
        Path.Combine(_folderPath, $"epg-matches-{EpgGuideStore.HashOf(playlistId)}.json");

    // Un matching vacío guardado es válido (pauta 71: ningún canal
    // casa); el fichero legacy vaciado lleva el PlaylistId vacío y
    // sigue sin valer para ninguna lista.
    private static EpgMatchSet? ToMatchSet(EpgMatchFile? file) =>
        file is null || string.IsNullOrWhiteSpace(file.PlaylistId)
            ? null
            : new EpgMatchSet(
                file.PlaylistId,
                file.EpgLoadedAt,
                // Colección o entradas nulas de un JSON con forma
                // corrupta se normalizan a vacío en vez de reventar
                // en el consumidor.
                (file.Matches ?? []).Where(match => match is not null).ToList(),
                file.SourceHash,
                file.ChannelIdsHash);
}
