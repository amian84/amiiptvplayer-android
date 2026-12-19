namespace AmiIptvPlayer.Application.Configuration;

// Ajustes generales exportables. La clave API de TMDB viaja también
// (decisión de David del 2026-12-15): quien la puso en Ajustes debe
// poder recuperarla al importar, y la UI avisa de que el fichero
// contiene datos sensibles. Nunca va a logs.
public sealed record ExportedSettings(
    bool ResetFiltersOnTabChange,
    bool HideSeparators,
    bool GroupChannels,
    bool HideAdultContent,
    int EpgRefreshIntervalHours,
    int PlaylistRefreshIntervalHours,
    bool RefreshPlaylistOnStartup,
    bool DebugLoggingEnabled,
    string? TmdbApiKey,
    // Ajustes del OSD (pauta 51), anulables para que un fichero
    // exportado por una versión anterior (sin estos campos) importe
    // con los defectos (audio español, subtítulos desactivados, sin
    // autorreproducir al volver a Inicio y siguiente episodio sí) en
    // vez de con el false/null de deserializar un campo ausente.
    string? PreferredAudioLanguage = null,
    string? PreferredSubtitleLanguage = null,
    bool? AutoPlayOnReturnHome = null,
    bool? AutoPlayNextEpisode = null)
{
    // ToString redactado: la clave de TMDB nunca debe salir en un
    // log o mensaje.
    public override string ToString() =>
        $"ExportedSettings {{ HideSeparators = {HideSeparators}, "
        + $"GroupChannels = {GroupChannels}, HideAdultContent = {HideAdultContent}, "
        + $"HasTmdbApiKey = {!string.IsNullOrEmpty(TmdbApiKey)} }}";
}
