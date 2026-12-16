using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

public sealed class SavedPlaylistStore : IPlaylistStore, IDisposable
{
    private readonly JsonFileStore<SavedPlaylistsFile> _store;
    private readonly TimeProvider _timeProvider;

    // Configuración EPG global anterior a la pauta 69 (modo en
    // preferencias y URL custom en epg-url.json), solo para migrarla a
    // la lista activa la primera vez que se leen las listas guardadas.
    private readonly IAppSettingsStore? _legacySettingsStore;
    private readonly JsonFileStore<string>? _legacyEpgUrlStore;

    // La migración se serializa: dos lecturas concurrentes al
    // arrancar no deben devolver una sin migrar ni migrar dos veces,
    // y el flag solo se marca tras persistir (si la escritura falla
    // o se cancela, se reintenta en la siguiente lectura).
    private readonly SemaphoreSlim _migrationLock = new(1, 1);
    private bool _epgConfigMigrated;

    public SavedPlaylistStore(
        TimeProvider timeProvider,
        JsonFileStore<SavedPlaylistsFile> store,
        IAppSettingsStore? legacySettingsStore = null,
        JsonFileStore<string>? legacyEpgUrlStore = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(store);
        _timeProvider = timeProvider;
        _store = store;
        _legacySettingsStore = legacySettingsStore;
        _legacyEpgUrlStore = legacyEpgUrlStore;
    }

    public async Task<IReadOnlyList<SavedPlaylist>> GetAllAsync(CancellationToken cancellationToken)
    {
        SavedPlaylistsFile? file = await ReadMigratedAsync(cancellationToken);
        return file?.Playlists ?? [];
    }

    public async Task<SavedPlaylist?> GetActiveAsync(CancellationToken cancellationToken)
    {
        SavedPlaylistsFile? file = await ReadMigratedAsync(cancellationToken);
        return file is null || file.ActiveId is null
            ? null
            : file.Playlists.FirstOrDefault(p => p.Id == file.ActiveId);
    }

    public async Task SaveAsync(SavedPlaylist playlist, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        SavedPlaylistsFile file = await ReadMigratedAsync(cancellationToken)
            ?? new SavedPlaylistsFile([], null);

        SavedPlaylist stamped = playlist with { LastUpdatedUtc = _timeProvider.GetUtcNow() };
        var playlists = file.Playlists.ToList();
        int index = playlists.FindIndex(p => p.Id == stamped.Id);
        if (index >= 0)
        {
            playlists[index] = stamped;
        }
        else
        {
            playlists.Add(stamped);
        }

        string? activeId = file.ActiveId ?? stamped.Id;
        await _store.WriteAsync(new SavedPlaylistsFile(playlists, activeId), cancellationToken);
    }

    public async Task SetActiveAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        SavedPlaylistsFile? file = await ReadMigratedAsync(cancellationToken);
        if (file is null || file.Playlists.All(p => p.Id != id))
        {
            return;
        }

        await _store.WriteAsync(file with { ActiveId = id }, cancellationToken);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        SavedPlaylistsFile? file = await ReadMigratedAsync(cancellationToken);
        if (file is null)
        {
            return;
        }

        var playlists = file.Playlists
            .Where(p => p.Id != id)
            .ToList();
        string? activeId = file.ActiveId == id ? null : file.ActiveId;
        await _store.WriteAsync(new SavedPlaylistsFile(playlists, activeId), cancellationToken);
    }

    public async Task ReplaceAllAsync(
        IReadOnlyList<SavedPlaylist> playlists,
        string? activeId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlists);
        string? validActiveId = playlists.Any(p => p.Id == activeId) ? activeId : null;
        await _store.WriteAsync(
            new SavedPlaylistsFile(playlists.ToList(), validActiveId),
            cancellationToken);
        _epgConfigMigrated = true;
    }

    // Lee las listas y, la primera vez, migra la configuración EPG
    // global anterior a la pauta 69: pasa a ser la de la lista activa
    // (o la de la primera si no hay activa), sin perderla, y el resto
    // de listas quedan en «por defecto». Las listas que ya traen su
    // configuración no se tocan. Sin almacenes legacy (tests) no hay
    // nada que migrar: una lista sin configuración se lee como «por
    // defecto» (EpgSource.ModeFor).
    private async Task<SavedPlaylistsFile?> ReadMigratedAsync(CancellationToken cancellationToken)
    {
        SavedPlaylistsFile? file = Normalize(await _store.ReadAsync(cancellationToken));
        if (_epgConfigMigrated || file is null || file.Playlists.All(p => p.EpgMode is not null))
        {
            _epgConfigMigrated = true;
            return file;
        }

        await _migrationLock.WaitAsync(cancellationToken);
        try
        {
            // Releer dentro del lock: otra lectura concurrente puede
            // haber migrado ya mientras se esperaba.
            file = Normalize(await _store.ReadAsync(cancellationToken));
            if (_epgConfigMigrated || file is null || file.Playlists.All(p => p.EpgMode is not null))
            {
                _epgConfigMigrated = true;
                return file;
            }

            if (_legacySettingsStore is null && _legacyEpgUrlStore is null)
            {
                _epgConfigMigrated = true;
                return file;
            }

            EpgSourceMode legacyMode = _legacySettingsStore is null
                ? EpgSourceMode.Default
                : await _legacySettingsStore.GetEpgSourceModeAsync(cancellationToken);
            string? legacyUrl = _legacyEpgUrlStore is null
                ? null
                : await _legacyEpgUrlStore.ReadAsync(cancellationToken);
            // Heredera: la activa si existe; si ActiveId apunta a una
            // lista ya borrada, la primera (antes ninguna heredaba y
            // la configuración custom se perdía).
            string? heirId = file.Playlists.Any(p => p.Id == file.ActiveId)
                ? file.ActiveId
                : file.Playlists.Count > 0 ? file.Playlists[0].Id : null;
            var playlists = file.Playlists
                .Select(playlist => playlist.EpgMode is not null
                    ? playlist
                    : playlist.Id == heirId
                        ? playlist with
                        {
                            EpgMode = legacyMode,
                            EpgCustomUrl = string.IsNullOrWhiteSpace(legacyUrl) ? null : legacyUrl.Trim(),
                        }
                        : playlist with { EpgMode = EpgSourceMode.Default, EpgCustomUrl = null })
                .ToList();
            SavedPlaylistsFile migrated = file with { Playlists = playlists };
            await _store.WriteAsync(migrated, cancellationToken);
            _epgConfigMigrated = true;
            return migrated;
        }
        finally
        {
            _migrationLock.Release();
        }
    }

    public void Dispose() => _migrationLock.Dispose();

    // JSON con forma corrupta (colección o entradas nulas) se
    // normaliza a vacío / se descartan las entradas inservibles en
    // vez de reventar con NullReferenceException.
    private static SavedPlaylistsFile? Normalize(SavedPlaylistsFile? file)
    {
        if (file is null)
        {
            return null;
        }

        var playlists = (file.Playlists ?? [])
            .Where(playlist => playlist is not null && playlist.Id is not null && playlist.Url is not null)
            .ToList();
        return file with { Playlists = playlists };
    }
}
