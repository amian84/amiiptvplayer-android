using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

public sealed record ChannelsViewModelDependencies(
    PlaylistService PlaylistService,
    IPlaylistStore PlaylistStore,
    IFavouriteStore FavouriteStore,
    IHistoryStore HistoryStore,
    PlayerViewModel PlayerViewModel,
    IAppSettingsStore AppSettingsStore,
    ILogger<ChannelsViewModel> Logger,
    IEpgService EpgService,
    IEpgMatchStore EpgMatchStore,
    TimeProvider TimeProvider,
    IEpgDiagnosticsStore EpgDiagnosticsStore,
    IChannelVariantPicker VariantPicker,
    IPlaybackCoordinator PlaybackCoordinator,
    ILogService LogService,
    // Caché local de la lista (pauta 53): opcional, sin ella siempre se
    // descarga la lista, como antes.
    IPlaylistCacheStore? PlaylistCacheStore = null,
    // Registro de notificaciones internas (pauta 73): opcional, sin él
    // los eventos de lista/EPG no se apuntan en la sección
    // «Notificaciones».
    INotificationService? NotificationService = null,
    // Intervalo del doble toque en el vídeo en línea: opcional,
    // sin él se usa el defecto de 10 s.
    IPlayerSettingsStore? PlayerSettingsStore = null,
    // Navegación y despachador de UI de la plataforma: opcionales,
    // sin ellos no se navega (tests) y el OSD se aplica en el hilo
    // que llama, como antes sin plataforma.
    INavigationService? NavigationService = null,
    IUiDispatcher? UiDispatcher = null);
