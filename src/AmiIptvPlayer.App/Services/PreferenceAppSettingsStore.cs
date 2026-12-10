using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.App.Services;

public sealed class PreferenceAppSettingsStore : IAppSettingsStore
{
    private const string ResetFiltersOnTabChangeKey = "app_reset_filters_on_tab_change";
    private const string EpgRefreshIntervalHoursKey = "app_epg_refresh_interval_hours";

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
}
