using AmiIptvPlayer.Application.DependencyInjection;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Infrastructure.Persistence;
using AmiIptvPlayer.Infrastructure.Playlists;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;

namespace AmiIptvPlayer.Infrastructure.DependencyInjection;

public static class InfrastructureExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(PlaylistOptions.Default);
        services.AddHttpClient<IPlaylistLoader, PlaylistClientAdapter>()
            .AddStandardResilienceHandler(handler =>
            {
                handler.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(PlaylistOptions.Default.DefaultTimeoutSeconds);
            });
        services.AddSingleton<IPlaylistStore, SavedPlaylistStore>();
        services.AddSingleton<IFavouriteStore, FavouriteStore>();
        services.AddSingleton<IThemeStore, ThemeStore>();
        services.AddSingleton<IHistoryStore, HistoryStore>();
        return services;
    }

    public static IServiceCollection AddApplication(this IServiceCollection services) =>
        ApplicationExtensions.AddApplication(services);
}
