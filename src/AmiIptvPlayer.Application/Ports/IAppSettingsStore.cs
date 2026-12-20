using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

public interface IAppSettingsStore
{
    // Modo de EPG por defecto de una lista nueva (pautas 60 y 69): la
    // guía del servidor de la lista. La configuración de EPG ya no es
    // global: vive en cada lista guardada (SavedPlaylist.EpgMode /
    // EpgCustomUrl). GetEpgSourceModeAsync queda solo para leer el
    // modo global anterior a la pauta 69 en la migración.
    const EpgSourceMode DefaultEpgSourceMode = EpgSourceMode.Default;

    // Periodicidad de actualización de la EPG, en horas.
    const int DefaultEpgRefreshIntervalHours = 24;

    // Periodicidad de actualización de la lista, en horas (pauta 53):
    // al arrancar, si la copia cacheada es más antigua, se descarga la
    // lista; si no, se usa la cacheada. Por defecto 5 h.
    const int DefaultPlaylistRefreshIntervalHours = 5;

    // Refrescar la lista al arrancar (pauta 53): si está activado, al
    // arrancar se descarga la lista aunque la caché esté vigente; si
    // está desactivado (por defecto), se usa la cacheada.
    const bool DefaultRefreshPlaylistOnStartup = false;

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

    // OSD propio (pauta 51): idioma de audio preferido (español por
    // defecto) y de subtítulos preferidos (desactivados por
    // defecto), aplicados al reproducir vía
    // TrackSelectionParameters de Media3. Los códigos y sus
    // etiquetas viven en Domain (TrackLanguages).
    const string DefaultPreferredAudioLanguage = TrackLanguages.DefaultAudioCode;

    const string DefaultPreferredSubtitleLanguage = TrackLanguages.SubtitlesOffCode;

    // Al volver a Inicio con algo seleccionado se queda en pausa por
    // donde iba, sin autorreproducir (pauta 51), salvo que el
    // usuario active esto en Ajustes.
    const bool DefaultAutoPlayOnReturnHome = false;

    // Al terminar un episodio pasa solo al siguiente (pauta 51),
    // por defecto sí; se puede desactivar en Ajustes.
    const bool DefaultAutoPlayNextEpisode = true;

    Task<bool> GetResetFiltersOnTabChangeAsync(CancellationToken cancellationToken);

    Task SaveResetFiltersOnTabChangeAsync(bool value, CancellationToken cancellationToken);

    Task<EpgSourceMode> GetEpgSourceModeAsync(CancellationToken cancellationToken);

    Task<int> GetEpgRefreshIntervalHoursAsync(CancellationToken cancellationToken);

    Task SaveEpgRefreshIntervalHoursAsync(int hours, CancellationToken cancellationToken);

    Task<int> GetPlaylistRefreshIntervalHoursAsync(CancellationToken cancellationToken);

    Task SavePlaylistRefreshIntervalHoursAsync(int hours, CancellationToken cancellationToken);

    Task<bool> GetRefreshPlaylistOnStartupAsync(CancellationToken cancellationToken);

    Task SaveRefreshPlaylistOnStartupAsync(bool value, CancellationToken cancellationToken);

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

    Task<string> GetPreferredAudioLanguageAsync(CancellationToken cancellationToken);

    Task SavePreferredAudioLanguageAsync(string languageCode, CancellationToken cancellationToken);

    Task<string> GetPreferredSubtitleLanguageAsync(CancellationToken cancellationToken);

    Task SavePreferredSubtitleLanguageAsync(string languageCode, CancellationToken cancellationToken);

    Task<bool> GetAutoPlayOnReturnHomeAsync(CancellationToken cancellationToken);

    Task SaveAutoPlayOnReturnHomeAsync(bool value, CancellationToken cancellationToken);

    Task<bool> GetAutoPlayNextEpisodeAsync(CancellationToken cancellationToken);

    Task SaveAutoPlayNextEpisodeAsync(bool value, CancellationToken cancellationToken);

    // Última versión de «Novedades» leída: si la de la versión en
    // ejecución es otra, el menú enseña el puntito rojo hasta que
    // el usuario la abre.
    Task<string?> GetLastReadChangelogVersionAsync(CancellationToken cancellationToken);

    Task SaveLastReadChangelogVersionAsync(string version, CancellationToken cancellationToken);
}
