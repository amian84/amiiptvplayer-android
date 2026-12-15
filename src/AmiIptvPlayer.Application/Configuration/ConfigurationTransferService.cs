using System.Text.Json;
using System.Text.Json.Serialization;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;

namespace AmiIptvPlayer.Application.Configuration;

// Exporta e importa la configuración del usuario como JSON
// portable y versionado (decisión de David del 2026-12-15):
// facilidad gratuita manual para no perderla al desinstalar,
// frente a la futura sincronización cloud de pago. El fichero
// contiene las listas (con posibles credenciales en sus URLs) y
// la clave API de TMDB: es para el propio usuario y la UI avisa
// de guardarlo en sitio seguro. Nunca se registra ninguna URL ni
// la clave en logs; los errores van en español sin el mensaje
// crudo de la excepción.
//
// No viajan las cachés (copia de lista, guía EPG, matching: se
// regeneran solas), ni los logs, ni las notificaciones. Al
// importar se borran las cachés de las listas que ya no existan
// (o cuya URL haya cambiado) para dejar la app consistente.
public sealed class ConfigurationTransferService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IPlaylistStore _playlistStore;
    private readonly IFavouriteStore _favouriteStore;
    private readonly IHistoryStore _historyStore;
    private readonly IAppSettingsStore _appSettingsStore;
    private readonly IThemeStore _themeStore;
    private readonly IPlaylistCacheStore? _playlistCacheStore;
    private readonly IEpgGuideStore? _epgGuideStore;
    private readonly IEpgMatchStore? _epgMatchStore;
    private readonly TimeProvider _timeProvider;

    public ConfigurationTransferService(
        IPlaylistStore playlistStore,
        IFavouriteStore favouriteStore,
        IHistoryStore historyStore,
        IAppSettingsStore appSettingsStore,
        IThemeStore themeStore,
        TimeProvider timeProvider,
        IPlaylistCacheStore? playlistCacheStore = null,
        IEpgGuideStore? epgGuideStore = null,
        IEpgMatchStore? epgMatchStore = null)
    {
        ArgumentNullException.ThrowIfNull(playlistStore);
        ArgumentNullException.ThrowIfNull(favouriteStore);
        ArgumentNullException.ThrowIfNull(historyStore);
        ArgumentNullException.ThrowIfNull(appSettingsStore);
        ArgumentNullException.ThrowIfNull(themeStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _playlistStore = playlistStore;
        _favouriteStore = favouriteStore;
        _historyStore = historyStore;
        _appSettingsStore = appSettingsStore;
        _themeStore = themeStore;
        _timeProvider = timeProvider;
        _playlistCacheStore = playlistCacheStore;
        _epgGuideStore = epgGuideStore;
        _epgMatchStore = epgMatchStore;
    }

    // JSON de la configuración actual, listo para guardar o
    // compartir como fichero.
    public async Task<string> ExportJsonAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<SavedPlaylist> playlists =
            await _playlistStore.GetAllAsync(cancellationToken);
        SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);
        ThemeChoice? theme = await _themeStore.GetAsync(cancellationToken);
        var export = new AppConfigurationExport(
            AppConfigurationExport.CurrentVersion,
            _timeProvider.GetUtcNow(),
            playlists.Select(ToExported).ToList(),
            active?.Id,
            new ExportedSettings(
                await _appSettingsStore.GetResetFiltersOnTabChangeAsync(cancellationToken),
                await _appSettingsStore.GetHideSeparatorsAsync(cancellationToken),
                await _appSettingsStore.GetGroupChannelsAsync(cancellationToken),
                await _appSettingsStore.GetHideAdultContentAsync(cancellationToken),
                await _appSettingsStore.GetEpgRefreshIntervalHoursAsync(cancellationToken),
                await _appSettingsStore.GetPlaylistRefreshIntervalHoursAsync(cancellationToken),
                await _appSettingsStore.GetRefreshPlaylistOnStartupAsync(cancellationToken),
                await _appSettingsStore.GetDebugLoggingEnabledAsync(cancellationToken),
                await _appSettingsStore.GetTmdbApiKeyAsync(cancellationToken)),
            theme is null
                ? null
                : new ExportedTheme(theme.Preset.ToString(), theme.CustomHex, theme.IsDark),
            (await _favouriteStore.GetAllAsync(cancellationToken))
                .Select(url => url.AbsoluteUri)
                .ToList(),
            (await _historyStore.GetRecentAsync(cancellationToken))
                .Select(url => url.AbsoluteUri)
                .ToList());
        return JsonSerializer.Serialize(export, JsonOptions);
    }

    // Lee y valida un fichero exportado sin aplicar nada: versión
    // soportada y estructura sana. La UI confirma con el usuario
    // antes de llamar a ImportAsync.
    public static Result<AppConfigurationExport> Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        AppConfigurationExport? export;
        try
        {
            export = JsonSerializer.Deserialize<AppConfigurationExport>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return Result.Failure<AppConfigurationExport>(ConfigurationErrors.InvalidFile);
        }

        if (export is null)
        {
            return Result.Failure<AppConfigurationExport>(ConfigurationErrors.InvalidFile);
        }

        if (export.Version > AppConfigurationExport.CurrentVersion)
        {
            return Result.Failure<AppConfigurationExport>(
                ConfigurationErrors.UnsupportedVersion);
        }

        if (export.Version < 1
            || export.Playlists is null
            || export.Settings is null
            || export.Favourites is null
            || export.History is null
            || export.Playlists.Any(playlist => !IsValid(playlist)))
        {
            return Result.Failure<AppConfigurationExport>(ConfigurationErrors.InvalidFile);
        }

        return Result.Success(export);
    }

    // Aplica una configuración ya validada sustituyendo la actual:
    // listas y activa, ajustes (incluida la clave de TMDB), tema,
    // favoritos e historial, y borra las cachés de las listas que
    // ya no existan o cuya URL haya cambiado.
    public async Task<Result> ImportAsync(
        AppConfigurationExport export,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(export);
        if (export.Version > AppConfigurationExport.CurrentVersion)
        {
            return Result.Failure(ConfigurationErrors.UnsupportedVersion);
        }

        IReadOnlyList<SavedPlaylist> previous =
            await _playlistStore.GetAllAsync(cancellationToken);
        var imported = export.Playlists.Select(ToSaved).ToList();
        string? activeId = imported.Any(p => p.Id == export.ActivePlaylistId)
            ? export.ActivePlaylistId
            : null;

        await _playlistStore.ReplaceAllAsync(imported, activeId, cancellationToken);
        await ApplySettingsAsync(export.Settings, cancellationToken);
        if (ToTheme(export.Theme) is { } theme)
        {
            await _themeStore.SaveAsync(theme, cancellationToken);
        }

        await _favouriteStore.ReplaceAllAsync(
            ParseUris(export.Favourites),
            cancellationToken);
        await _historyStore.ReplaceAllAsync(
            ParseUris(export.History),
            cancellationToken);
        await DeleteStaleCachesAsync(previous, imported, cancellationToken);
        return Result.Success();
    }

    private async Task ApplySettingsAsync(
        ExportedSettings settings,
        CancellationToken cancellationToken)
    {
        await _appSettingsStore.SaveResetFiltersOnTabChangeAsync(
            settings.ResetFiltersOnTabChange,
            cancellationToken);
        await _appSettingsStore.SaveHideSeparatorsAsync(
            settings.HideSeparators,
            cancellationToken);
        await _appSettingsStore.SaveGroupChannelsAsync(
            settings.GroupChannels,
            cancellationToken);
        await _appSettingsStore.SaveHideAdultContentAsync(
            settings.HideAdultContent,
            cancellationToken);
        await _appSettingsStore.SaveEpgRefreshIntervalHoursAsync(
            settings.EpgRefreshIntervalHours,
            cancellationToken);
        await _appSettingsStore.SavePlaylistRefreshIntervalHoursAsync(
            settings.PlaylistRefreshIntervalHours,
            cancellationToken);
        await _appSettingsStore.SaveRefreshPlaylistOnStartupAsync(
            settings.RefreshPlaylistOnStartup,
            cancellationToken);
        await _appSettingsStore.SaveDebugLoggingEnabledAsync(
            settings.DebugLoggingEnabled,
            cancellationToken);
        await _appSettingsStore.SaveTmdbApiKeyAsync(
            string.IsNullOrWhiteSpace(settings.TmdbApiKey)
                ? null
                : settings.TmdbApiKey.Trim(),
            cancellationToken);
    }

    // Cachés de listas que desaparecen o cambian de URL: la copia
    // local va por hash de URL y la guía/matching por id de lista,
    // así que sin borrarlas quedarían huérfanas ocupando sitio y,
    // si un id se reutiliza con otra lista, con datos ajenos.
    private async Task DeleteStaleCachesAsync(
        IReadOnlyList<SavedPlaylist> previous,
        IReadOnlyList<SavedPlaylist> imported,
        CancellationToken cancellationToken)
    {
        foreach (SavedPlaylist old in previous)
        {
            SavedPlaylist? current = imported.FirstOrDefault(p => p.Id == old.Id);
            if (current is not null && current.Url == old.Url)
            {
                continue;
            }

            if (_playlistCacheStore is not null
                && imported.All(p => p.Url != old.Url))
            {
                await _playlistCacheStore.DeleteAsync(old.Url, cancellationToken);
            }

            if (current is null)
            {
                if (_epgGuideStore is not null)
                {
                    await _epgGuideStore.DeleteAsync(old.Id, cancellationToken);
                }

                if (_epgMatchStore is not null)
                {
                    await _epgMatchStore.DeleteAsync(old.Id, cancellationToken);
                }
            }
        }
    }

    private static bool IsValid(ExportedPlaylist? playlist) =>
        playlist is not null
        && !string.IsNullOrWhiteSpace(playlist.Id)
        && !string.IsNullOrWhiteSpace(playlist.Name)
        && Uri.TryCreate(playlist.Url, UriKind.Absolute, out Uri? url)
        && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);

    private static ExportedPlaylist ToExported(SavedPlaylist playlist) =>
        new(
            playlist.Id,
            playlist.Name,
            playlist.Url.AbsoluteUri,
            playlist.UserAgent,
            playlist.TimeoutSeconds,
            (playlist.EpgMode ?? EpgSourceMode.Default).ToString(),
            playlist.EpgCustomUrl);

    private static SavedPlaylist ToSaved(ExportedPlaylist playlist) =>
        new(
            playlist.Id,
            playlist.Name,
            new Uri(playlist.Url, UriKind.Absolute),
            playlist.UserAgent ?? string.Empty,
            playlist.TimeoutSeconds > 0 ? playlist.TimeoutSeconds : 30,
            null,
            Enum.TryParse(playlist.EpgMode, ignoreCase: true, out EpgSourceMode mode)
                ? mode
                : EpgSourceMode.Default,
            string.IsNullOrWhiteSpace(playlist.EpgCustomUrl)
                ? null
                : playlist.EpgCustomUrl.Trim());

    private static ThemeChoice? ToTheme(ExportedTheme? theme) =>
        theme is not null
        && Enum.TryParse(theme.Preset, ignoreCase: true, out ThemePreset preset)
        && Enum.IsDefined(preset)
            ? new ThemeChoice(preset, theme.CustomHex, theme.IsDark)
            : null;

    private static List<Uri> ParseUris(IReadOnlyList<string> values) =>
        values
            .Select(value => Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
                ? uri
                : null)
            .OfType<Uri>()
            .ToList();
}
