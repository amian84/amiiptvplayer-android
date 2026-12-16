namespace AmiIptvPlayer.Application.Configuration;

// Fichero de configuración exportado (decisión de David del
// 2026-12-15): facilidad gratuita manual para no perder la
// configuración al desinstalar, frente a la futura sincronización
// cloud de pago. JSON portable y versionado, sin nada específico de
// Android, importable mañana en otra app de AmiIptv.
//
// Entra todo lo que el usuario configura: listas guardadas con su
// EPG por lista, lista activa, ajustes generales, tema, favoritos,
// historial y la clave API de TMDB. No entran las cachés (copia de
// lista, guía EPG, matching: se regeneran solas), ni los logs, ni
// las notificaciones internas.
public sealed record AppConfigurationExport(
    int Version,
    DateTimeOffset ExportedAtUtc,
    IReadOnlyList<ExportedPlaylist> Playlists,
    string? ActivePlaylistId,
    ExportedSettings Settings,
    ExportedTheme? Theme,
    IReadOnlyList<string> Favourites,
    IReadOnlyList<string> History)
{
    public const int CurrentVersion = 1;

    // ToString redactado: las listas pueden llevar credenciales y
    // la clave de TMDB es secreta; solo conteos.
    public override string ToString() =>
        $"AppConfigurationExport {{ Version = {Version}, "
        + $"Playlists = {Playlists?.Count ?? 0}, "
        + $"Favourites = {Favourites?.Count ?? 0}, "
        + $"History = {History?.Count ?? 0} }}";
}
