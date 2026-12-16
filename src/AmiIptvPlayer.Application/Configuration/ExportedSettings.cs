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
    string? TmdbApiKey)
{
    // ToString redactado: la clave de TMDB nunca debe salir en un
    // log o mensaje.
    public override string ToString() =>
        $"ExportedSettings {{ HideSeparators = {HideSeparators}, "
        + $"GroupChannels = {GroupChannels}, HideAdultContent = {HideAdultContent}, "
        + $"HasTmdbApiKey = {!string.IsNullOrEmpty(TmdbApiKey)} }}";
}
