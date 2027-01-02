using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Configuration;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Application.Themes;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

public sealed record SettingsViewModelDependencies(
    PlaylistService PlaylistService,
    IPlaylistStore PlaylistStore,
    IFavouriteStore FavouriteStore,
    IHistoryStore HistoryStore,
    IAppSettingsStore AppSettingsStore,
    ILogger<SettingsViewModel> Logger,
    string AppVersion,
    IEpgService EpgService,
    IEpgDiagnosticsStore EpgDiagnosticsStore,
    ILogService LogService,
    // Lista activa en memoria (pauta 53): para refrescar la lista desde
    // Ajustes y contar los canales sin descargar de nuevo. Opcional: sin
    // él, el conteo descarga la lista como antes.
    ChannelsViewModel? ChannelsViewModel = null,
    // Copia local por lista (pauta 67): para contar los canales de la
    // lista activa cuando la que hay en memoria es la anterior (la
    // recarga aún no terminó o falló), sin descargar nada (pauta 66).
    // Opcional: sin ella, ese conteo sale a 0 hasta que la recarga
    // termina y el contador se actualiza solo.
    IPlaylistCacheStore? PlaylistCacheStore = null,
    // Registro de notificaciones internas (pauta 73): opcional, sin él
    // el refresco manual de la EPG no se apunta en la sección
    // «Notificaciones».
    INotificationService? NotificationService = null,
    // Exportar/importar configuración (decisión de David del
    // 2026-12-15): opcional, sin él los botones lo dicen en el
    // estado en vez de fallar. ThemeService aplica el tema
    // importado sin reiniciar.
    ConfigurationTransferService? ConfigurationTransfer = null,
    ThemeService? ThemeService = null,
    // Fichero temporal de la configuración exportada en la caché
    // privada: opcional, sin él exportar no está disponible y la
    // limpieza al abrir Ajustes no hace nada (decisión de
    // David del 2026-12-16, OQ-2).
    IExportedConfigurationFileStore? ExportedConfigurationFile = null,
    // Intervalo del doble toque en el vídeo (ajuste solo de la
    // app): opcional, sin él Ajustes enseña el defecto y no
    // guarda nada.
    IPlayerSettingsStore? PlayerSettingsStore = null,
    // Navegación/diálogos y compartir/elegir ficheros de la
    // plataforma: opcionales, sin ellos confirmar sigue (como sin
    // Shell) y compartir/elegir no están disponibles (tests).
    INavigationService? NavigationService = null,
    IPlatformFileService? PlatformFileService = null);
