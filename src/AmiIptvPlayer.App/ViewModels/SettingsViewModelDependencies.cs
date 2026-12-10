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
    ILogService LogService);
