using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.Services;

public sealed class PreferenceAppSettingsStore : IAppSettingsStore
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

    // Clave del interruptor de registros de depuración (pauta 47):
    // pública para que App la lea al arrancar y sincronice el servicio
    // de logs antes del primer paso del arranque.
    public const string DebugLoggingEnabledKey = "app_debug_logging_enabled";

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
        return Task.FromResult(
            Enum.TryParse(stored, ignoreCase: true, out EpgSourceMode mode)
                ? mode
                : IAppSettingsStore.DefaultEpgSourceMode);
    }

    public Task SaveEpgSourceModeAsync(EpgSourceMode mode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(EpgSourceModeKey, mode.ToString());
        return Task.CompletedTask;
    }

    public Task<int> GetEpgRefreshIntervalHoursAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(EpgRefreshIntervalHoursKey, IAppSettingsStore.DefaultEpgRefreshIntervalHours));
    }

    public Task SaveEpgRefreshIntervalHoursAsync(int hours, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(EpgRefreshIntervalHoursKey, hours);
        return Task.CompletedTask;
    }

    public Task<int> GetPlaylistRefreshIntervalHoursAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(PlaylistRefreshIntervalHoursKey, IAppSettingsStore.DefaultPlaylistRefreshIntervalHours));
    }

    public Task SavePlaylistRefreshIntervalHoursAsync(int hours, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(PlaylistRefreshIntervalHoursKey, hours);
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
}
