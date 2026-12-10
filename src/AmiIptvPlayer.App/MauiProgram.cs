using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Results;
using AmiIptvPlayer.Infrastructure.DependencyInjection;
using CommunityToolkit.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        MauiAppBuilder builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            // Sin servicio en primer plano de Android: con true el
            // MediaElement publica la notificación «Ami IPTV se está
            // ejecutando» (sesión multimedia de ExoPlayer) aunque no
            // suene nada. Decisión de David (pauta 21): que no aparezca
            // en ningún caso, ni reproduciendo ni en pausa.
            .UseMauiCommunityToolkitMediaElement(false);

        builder.Services.AddApplication();
        builder.Services.AddInfrastructure();
        builder.Services.AddSingleton<IThemeApplier, MauiThemeApplier>();
        builder.Services.AddSingleton<IAppSettingsStore, PreferenceAppSettingsStore>();
        builder.Services.AddSingleton<IChannelVariantPicker, ShellChannelVariantPicker>();
        builder.Services.AddSingleton<IPlaybackCoordinator, PlaybackCoordinator>();
        builder.Services.AddSingleton<ChannelsViewModelDependencies>();
        builder.Services.AddSingleton(sp => new SettingsViewModelDependencies(
            sp.GetRequiredService<PlaylistService>(),
            sp.GetRequiredService<IPlaylistStore>(),
            sp.GetRequiredService<IFavouriteStore>(),
            sp.GetRequiredService<IHistoryStore>(),
            sp.GetRequiredService<IAppSettingsStore>(),
            sp.GetRequiredService<ILogger<SettingsViewModel>>(),
            AppInfo.VersionString,
            sp.GetRequiredService<IEpgService>(),
            sp.GetRequiredService<IEpgDiagnosticsStore>(),
            sp.GetRequiredService<ILogService>()));
        builder.Services.AddSingleton<ChannelsViewModel>();
        builder.Services.AddSingleton<PlayerViewModel>();
        builder.Services.AddTransient<SeriesDetailViewModel>();
        builder.Services.AddTransient<MovieDetailViewModel>();
        builder.Services.AddTransient<EpisodeDetailViewModel>();
        builder.Services.AddTransient<SeriesListViewModel>();
        builder.Services.AddTransient<MoviesAllViewModel>();
        builder.Services.AddTransient<GuideViewModel>();
        builder.Services.AddTransient<AddPlaylistViewModel>();
        builder.Services.AddTransient<SettingsViewModel>();
        builder.Services.AddTransient<ThemesViewModel>();
        builder.Services.AddTransient<HomePage>();
        builder.Services.AddTransient<ChannelsPage>();
        builder.Services.AddTransient<FavouritesPage>();
        builder.Services.AddTransient<MoviesPage>();
        builder.Services.AddTransient<MoviesAllPage>();
        builder.Services.AddTransient<SeriesPage>();
        builder.Services.AddTransient<SeriesDetailPage>();
        builder.Services.AddTransient<MovieDetailPage>();
        builder.Services.AddTransient<EpisodeDetailPage>();
        builder.Services.AddTransient<GuidePage>();
        builder.Services.AddTransient<PlayerPage>();
        builder.Services.AddTransient<AddPlaylistPage>();
        builder.Services.AddTransient<SettingsPage>();
        builder.Services.AddTransient<ThemesPage>();

        MauiApp app = builder.Build();
        ValidateOptions();
        return app;
    }

    private static void ValidateOptions()
    {
        Result validation = PlaylistOptions.Default.Validate();
        if (validation.IsFailure)
        {
            throw new InvalidOperationException(validation.DomainError?.Message ?? "Invalid playlist options.");
        }
    }
}
