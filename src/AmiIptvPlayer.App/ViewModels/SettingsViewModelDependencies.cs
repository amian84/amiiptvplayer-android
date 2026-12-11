using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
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
    ChannelsViewModel? ChannelsViewModel = null);
