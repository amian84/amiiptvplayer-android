namespace AmiIptvPlayer.Application.Ports;

public interface IAppSettingsStore
{
    // Periodicidad de actualización de la EPG, en horas.
    const int DefaultEpgRefreshIntervalHours = 24;

    // Ocultar los canales separadores (ristras de "#" o "="), por defecto.
    const bool DefaultHideSeparators = true;

    // Agrupar los canales repetidos (variantes HD/FHD, opción A/B...),
    // por defecto.
    const bool DefaultGroupChannels = true;

    // Ocultar los grupos de contenido para adultos, por defecto
    // DESACTIVADO: con el ajuste apagado se ve todo como ahora.
    const bool DefaultHideAdultContent = false;

    // Registros de depuración (pauta 47): escribir el log de la app en
    // un fichero compartible, por defecto DESACTIVADO para que el
    // fichero no crezca siempre.
    const bool DefaultDebugLoggingEnabled = false;

    Task<bool> GetResetFiltersOnTabChangeAsync(CancellationToken cancellationToken);

    Task SaveResetFiltersOnTabChangeAsync(bool value, CancellationToken cancellationToken);

    Task<int> GetEpgRefreshIntervalHoursAsync(CancellationToken cancellationToken);

    Task SaveEpgRefreshIntervalHoursAsync(int hours, CancellationToken cancellationToken);

    Task<bool> GetHideSeparatorsAsync(CancellationToken cancellationToken);

    Task SaveHideSeparatorsAsync(bool value, CancellationToken cancellationToken);

    Task<bool> GetGroupChannelsAsync(CancellationToken cancellationToken);

    Task SaveGroupChannelsAsync(bool value, CancellationToken cancellationToken);

    Task<bool> GetHideAdultContentAsync(CancellationToken cancellationToken);

    Task SaveHideAdultContentAsync(bool value, CancellationToken cancellationToken);

    Task<bool> GetDebugLoggingEnabledAsync(CancellationToken cancellationToken);

    Task SaveDebugLoggingEnabledAsync(bool value, CancellationToken cancellationToken);

    // Clave API de TMDB, puesta por cada usuario que quiera información
    // extra de películas y series. Sin clave no hay matching TMDB.
    Task<string?> GetTmdbApiKeyAsync(CancellationToken cancellationToken);

    Task SaveTmdbApiKeyAsync(string? apiKey, CancellationToken cancellationToken);
}
