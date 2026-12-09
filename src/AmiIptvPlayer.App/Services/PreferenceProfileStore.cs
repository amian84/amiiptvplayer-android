using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.App.Services;

public sealed class PreferenceProfileStore : IProfileStore
{
    private const string DisplayNameKey = "profile_display_name";

    public Task<string> GetDisplayNameAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Preferences.Get(DisplayNameKey, string.Empty));
    }

    public Task SaveDisplayNameAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        cancellationToken.ThrowIfCancellationRequested();
        Preferences.Set(DisplayNameKey, name);
        return Task.CompletedTask;
    }
}
