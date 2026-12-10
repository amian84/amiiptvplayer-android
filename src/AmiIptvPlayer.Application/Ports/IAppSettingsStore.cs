namespace AmiIptvPlayer.Application.Ports;

public interface IAppSettingsStore
{
    // Periodicidad de actualización de la EPG, en horas.
    const int DefaultEpgRefreshIntervalHours = 24;

    Task<bool> GetResetFiltersOnTabChangeAsync(CancellationToken cancellationToken);

    Task SaveResetFiltersOnTabChangeAsync(bool value, CancellationToken cancellationToken);

    Task<int> GetEpgRefreshIntervalHoursAsync(CancellationToken cancellationToken);

    Task SaveEpgRefreshIntervalHoursAsync(int hours, CancellationToken cancellationToken);
}
