using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Results;
using AmiIptvPlayer.Infrastructure.DependencyInjection;
using CommunityToolkit.Maui;

namespace AmiIptvPlayer.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        MauiAppBuilder builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseMauiCommunityToolkitMediaElement(false);

        builder.Services.AddApplication();
        builder.Services.AddInfrastructure();
        builder.Services.AddSingleton<IThemeApplier, MauiThemeApplier>();
        builder.Services.AddSingleton<IProfileStore, PreferenceProfileStore>();
        builder.Services.AddSingleton<ChannelsViewModel>();
        builder.Services.AddSingleton<PlayerViewModel>();
        builder.Services.AddTransient<AddPlaylistViewModel>();
        builder.Services.AddTransient<ProfileViewModel>();
        builder.Services.AddTransient<ThemesViewModel>();
        builder.Services.AddTransient<ChannelsPage>();
        builder.Services.AddTransient<FavouritesPage>();
        builder.Services.AddTransient<MoviesPage>();
        builder.Services.AddTransient<PlayerPage>();
        builder.Services.AddTransient<AddPlaylistPage>();
        builder.Services.AddTransient<ProfilePage>();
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
