using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.Services;

public sealed class PreferenceAppSettingsStore : IAppSettingsStore, IPlayerSettingsStore
{
    private const string ResetFiltersOnTabChangeKey = "app_reset_filters_on_tab_change";
    private const string EpgSourceModeKey = "app_epg_source_mode";
    private const string EpgRefreshIntervalHoursKey = "app_epg_refresh_interval_hours";
    private const string PlaylistRefreshIntervalHoursKey = "app_playlist_refresh_interval_hours";
    private const string RefreshPlaylistOnStartupKey = "app_refresh_playlist_on_startup";
    private const string HideSeparatorsKey = "app_hide_separators";
    private const string GroupChannelsKey = "app_group_channels";
    private const string HideAdultContentKey = "app_hide_adult_content";
    private const string TmdbApiKeyKey = "TmdbApiKey";
    private const string PreferredAudioLanguageKey = "app_preferred_audio_language";
    private const string PreferredSubtitleLanguageKey = "app_preferred_subtitle_language";
    private const string AutoPlayOnReturnHomeKey = "app_autoplay_on_return_home";
    private const string AutoPlayNextEpisodeKey = "app_autoplay_next_episode";
    private const string SeekIntervalSecondsKey = "app_seek_interval_seconds";
    private const string LastReadChangelogVersionKey = "app_last_read_changelog_version";

    // Clave del interruptor de registros de depuración (pauta 47):
    // pública para que App la lea al arrancar y sincronice el servicio
    // de logs antes del primer paso del arranque.
    public const string DebugLoggingEnabledKey = "app_debug_logging_enabled";

    // Opciones que ofrece Ajustes para cada periodicidad: un valor
    // guardado fuera de estas opciones (legacy, corrupto o el 0 que
    // puede empujar el Picker al quedar sin selección) se normaliza
    // al defecto al leer y al guardar, para que el Picker nunca
    // quede en blanco ni se guarde un intervalo imposible.
    private static readonly int[] EpgRefreshIntervalOptions = [6, 12, 24, 48, 168];

    private static readonly int[] PlaylistRefreshIntervalOptions = [1, 3, 5, 12, 24];

    private static int NormalizeInterval(int hours, int[] options, int defaultHours) =>
        options.Contains(hours) ? hours : defaultHours;

    public Task<bool> GetResetFiltersOnTabChangeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(ResetFiltersOnTabChangeKey, true));
    }

    public Task SaveResetFiltersOnTabChangeAsync(bool value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(ResetFiltersOnTabChangeKey, value);
        return Task.CompletedTask;
    }

    public Task<EpgSourceMode> GetEpgSourceModeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string stored = Preferences.Get(EpgSourceModeKey, IAppSettingsStore.DefaultEpgSourceMode.ToString());
        // TryParse acepta también numéricos ("7"): sin IsDefined, un
        // valor guardado así daría un modo indefinido.
        return Task.FromResult(
            Enum.TryParse(stored, ignoreCase: true, out EpgSourceMode mode)
                && Enum.IsDefined(mode)
                ? mode
                : IAppSettingsStore.DefaultEpgSourceMode);
    }

    public Task<int> GetEpgRefreshIntervalHoursAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int stored = Preferences.Get(EpgRefreshIntervalHoursKey, IAppSettingsStore.DefaultEpgRefreshIntervalHours);
        return Task.FromResult(NormalizeInterval(
            stored,
            EpgRefreshIntervalOptions,
            IAppSettingsStore.DefaultEpgRefreshIntervalHours));
    }

    public Task SaveEpgRefreshIntervalHoursAsync(int hours, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(
            EpgRefreshIntervalHoursKey,
            NormalizeInterval(hours, EpgRefreshIntervalOptions, IAppSettingsStore.DefaultEpgRefreshIntervalHours));
        return Task.CompletedTask;
    }

    public Task<int> GetPlaylistRefreshIntervalHoursAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int stored = Preferences.Get(PlaylistRefreshIntervalHoursKey, IAppSettingsStore.DefaultPlaylistRefreshIntervalHours);
        return Task.FromResult(NormalizeInterval(
            stored,
            PlaylistRefreshIntervalOptions,
            IAppSettingsStore.DefaultPlaylistRefreshIntervalHours));
    }

    public Task SavePlaylistRefreshIntervalHoursAsync(int hours, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(
            PlaylistRefreshIntervalHoursKey,
            NormalizeInterval(hours, PlaylistRefreshIntervalOptions, IAppSettingsStore.DefaultPlaylistRefreshIntervalHours));
        return Task.CompletedTask;
    }

    public Task<bool> GetRefreshPlaylistOnStartupAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(RefreshPlaylistOnStartupKey, IAppSettingsStore.DefaultRefreshPlaylistOnStartup));
    }

    public Task SaveRefreshPlaylistOnStartupAsync(bool value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(RefreshPlaylistOnStartupKey, value);
        return Task.CompletedTask;
    }

    public Task<bool> GetHideSeparatorsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(HideSeparatorsKey, IAppSettingsStore.DefaultHideSeparators));
    }

    public Task SaveHideSeparatorsAsync(bool value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(HideSeparatorsKey, value);
        return Task.CompletedTask;
    }

    public Task<bool> GetGroupChannelsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(GroupChannelsKey, IAppSettingsStore.DefaultGroupChannels));
    }

    public Task SaveGroupChannelsAsync(bool value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(GroupChannelsKey, value);
        return Task.CompletedTask;
    }

    public Task<bool> GetHideAdultContentAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(HideAdultContentKey, IAppSettingsStore.DefaultHideAdultContent));
    }

    public Task SaveHideAdultContentAsync(bool value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(HideAdultContentKey, value);
        return Task.CompletedTask;
    }

    public Task<bool> GetDebugLoggingEnabledAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(DebugLoggingEnabledKey, IAppSettingsStore.DefaultDebugLoggingEnabled));
    }

    public Task SaveDebugLoggingEnabledAsync(bool value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(DebugLoggingEnabledKey, value);
        return Task.CompletedTask;
    }

    public Task<string?> GetTmdbApiKeyAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string stored = Preferences.Get(TmdbApiKeyKey, string.Empty);
        return Task.FromResult(string.IsNullOrWhiteSpace(stored) ? null : stored);
    }

    public Task SaveTmdbApiKeyAsync(string? apiKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(TmdbApiKeyKey, string.IsNullOrWhiteSpace(apiKey) ? string.Empty : apiKey.Trim());
        return Task.CompletedTask;
    }

    public Task<string> GetPreferredAudioLanguageAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string stored = Preferences.Get(
            PreferredAudioLanguageKey,
            IAppSettingsStore.DefaultPreferredAudioLanguage);
        return Task.FromResult(TrackLanguages.NormalizeAudioCode(stored));
    }

    public Task SavePreferredAudioLanguageAsync(string languageCode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(PreferredAudioLanguageKey, TrackLanguages.NormalizeAudioCode(languageCode));
        return Task.CompletedTask;
    }

    public Task<string> GetPreferredSubtitleLanguageAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string stored = Preferences.Get(
            PreferredSubtitleLanguageKey,
            IAppSettingsStore.DefaultPreferredSubtitleLanguage);
        return Task.FromResult(TrackLanguages.NormalizeSubtitleCode(stored));
    }

    public Task SavePreferredSubtitleLanguageAsync(string languageCode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(PreferredSubtitleLanguageKey, TrackLanguages.NormalizeSubtitleCode(languageCode));
        return Task.CompletedTask;
    }

    public Task<bool> GetAutoPlayOnReturnHomeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(
            AutoPlayOnReturnHomeKey,
            IAppSettingsStore.DefaultAutoPlayOnReturnHome));
    }

    public Task SaveAutoPlayOnReturnHomeAsync(bool value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(AutoPlayOnReturnHomeKey, value);
        return Task.CompletedTask;
    }

    public Task<bool> GetAutoPlayNextEpisodeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(
            AutoPlayNextEpisodeKey,
            IAppSettingsStore.DefaultAutoPlayNextEpisode));
    }

    public Task SaveAutoPlayNextEpisodeAsync(bool value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(AutoPlayNextEpisodeKey, value);
        return Task.CompletedTask;
    }

    // Doble toque en el vídeo (IPlayerSettingsStore): intervalo
    // de avance/retroceso en segundos, normalizado a las
    // opciones de Ajustes.
    public Task<int> GetSeekIntervalSecondsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int stored = Preferences.Get(
            SeekIntervalSecondsKey,
            IPlayerSettingsStore.DefaultSeekIntervalSeconds);
        return Task.FromResult(IPlayerSettingsStore.NormalizeSeekInterval(stored));
    }

    public Task SaveSeekIntervalSecondsAsync(int seconds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(
            SeekIntervalSecondsKey,
            IPlayerSettingsStore.NormalizeSeekInterval(seconds));
        return Task.CompletedTask;
    }

    public Task<string?> GetLastReadChangelogVersionAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string stored = Preferences.Get(LastReadChangelogVersionKey, string.Empty);
        return Task.FromResult(string.IsNullOrWhiteSpace(stored) ? null : stored);
    }

    public Task SaveLastReadChangelogVersionAsync(string version, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(LastReadChangelogVersionKey, version.Trim());
        return Task.CompletedTask;
    }
}
