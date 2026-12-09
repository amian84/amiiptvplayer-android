namespace AmiIptvPlayer.Application.Ports;

public interface IAppSettingsStore
{
    Task<bool> GetResetFiltersOnTabChangeAsync(CancellationToken cancellationToken);

    Task SaveResetFiltersOnTabChangeAsync(bool value, CancellationToken cancellationToken);
}
