using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views;
using AmiIptvPlayer.App.Views.Controls;
using AmiIptvPlayer.Application.Configuration;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Application.Themes;
using AmiIptvPlayer.Domain.Results;
using AmiIptvPlayer.Infrastructure.DependencyInjection;
using AmiIptvPlayer.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Storage;

#if ANDROID
using AmiIptvPlayer.App.Platforms.Android.Handlers;
#endif

namespace AmiIptvPlayer.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        MauiAppBuilder builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
#if ANDROID
            // Reproductor propio (pauta 50): ExoPlayer con la extensión
            // FFmpeg, en vez del MediaElement del toolkit, que no deja
            // inyectar renderers. Sin el toolkit tampoco hay servicio en
            // primer plano de Android, así que nunca aparece la
            // notificación «Ami IPTV se está ejecutando» (decisión de
            // David, pauta 21: eliminada del todo).
            .ConfigureMauiHandlers(handlers =>
            {
                handlers.AddHandler<ExoPlayerView, ExoPlayerViewHandler>();
            })
#endif
            ;

        builder.Services.AddApplication();
        // Antes que Infrastructure: EpgService depende del ajuste de
        // fuente EPG (pauta 60) que vive en IAppSettingsStore.
        builder.Services.AddSingleton<PreferenceAppSettingsStore>();
        builder.Services.AddSingleton<IAppSettingsStore>(sp =>
            sp.GetRequiredService<PreferenceAppSettingsStore>());
        builder.Services.AddSingleton<IPlayerSettingsStore>(sp =>
            sp.GetRequiredService<PreferenceAppSettingsStore>());
        builder.Services.AddInfrastructure();
        // Fichero temporal de la configuración exportada: vive en la
        // caché privada (FileSystem.CacheDirectory es de MAUI, por eso
        // se registra aquí y no en Infrastructure) solo para compartirlo;
        // se borra al arrancar y al abrir Ajustes (decisión de David
        // del 2026-12-16, OQ-2).
        builder.Services.AddSingleton<IExportedConfigurationFileStore>(sp =>
            new ExportedConfigurationFileStore(
                Path.Combine(
                    FileSystem.CacheDirectory,
                    ExportedConfigurationFileStore.FileName),
                sp.GetService<ILogger<ExportedConfigurationFileStore>>()));
        builder.Services.AddSingleton<IThemeApplier, MauiThemeApplier>();
        builder.Services.AddSingleton<IChannelVariantPicker, ShellChannelVariantPicker>();
        builder.Services.AddSingleton<IPlaybackCoordinator, PlaybackCoordinator>();
        // Contratos de plataforma de la presentación compartida:
        // navegación/diálogos del Shell, Share/selector de
        // ficheros y despachador al hilo principal.
        builder.Services.AddSingleton<INavigationService, ShellNavigationService>();
        builder.Services.AddSingleton<IPlatformFileService, MauiPlatformFileService>();
        builder.Services.AddSingleton<IUiDispatcher, MauiUiDispatcher>();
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
            sp.GetRequiredService<ILogService>(),
            sp.GetRequiredService<ChannelsViewModel>(),
            sp.GetRequiredService<IPlaylistCacheStore>(),
            sp.GetRequiredService<INotificationService>(),
            sp.GetRequiredService<ConfigurationTransferService>(),
            sp.GetRequiredService<ThemeService>(),
            sp.GetRequiredService<IExportedConfigurationFileStore>(),
            sp.GetRequiredService<IPlayerSettingsStore>(),
            sp.GetRequiredService<INavigationService>(),
            sp.GetRequiredService<IPlatformFileService>()));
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
        builder.Services.AddTransient<NotificationsViewModel>();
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
        builder.Services.AddTransient<PlayerSidebarViewModel>();
        builder.Services.AddTransient<PlayerPage>();
        builder.Services.AddTransient<AddPlaylistPage>();
        builder.Services.AddTransient<SettingsPage>();
        builder.Services.AddTransient<ThemesPage>();
        builder.Services.AddTransient<NotificationsPage>();
        // «Novedades»: cambios de la versión en ejecución desde
        // changelog/<versión>.md embebido, sin red.
        builder.Services.AddSingleton(sp => new ChangelogViewModel(
            AppInfo.VersionString,
            EmbeddedChangelog.Read(),
            sp.GetRequiredService<IAppSettingsStore>(),
            EmbeddedChangelog.ReadPublishedVersion()));
        builder.Services.AddTransient<ChangelogPage>();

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
