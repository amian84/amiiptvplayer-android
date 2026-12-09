using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.App.Services;

public sealed class PreferenceAppSettingsStore : IAppSettingsStore
{
    private const string ResetFiltersOnTabChangeKey = "app_reset_filters_on_tab_change";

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
}
