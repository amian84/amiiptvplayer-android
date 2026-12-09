using AmiIptvPlayer.Application.DependencyInjection;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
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
        services.AddSingleton<IPlaylistStore>(provider =>
            new SavedPlaylistStore(
                provider.GetRequiredService<TimeProvider>(),
                new JsonFileStore<SavedPlaylistsFile>(LocalFilePath("playlists.json"))));
        services.AddSingleton<IFavouriteStore>(_ =>
            new FavouriteStore(new JsonFileStore<List<string>>(LocalFilePath("favourites.json"))));
        services.AddSingleton<IThemeStore>(_ =>
            new ThemeStore(new JsonFileStore<ThemeChoice>(LocalFilePath("theme.json"))));
        services.AddSingleton<IHistoryStore>(_ =>
            new HistoryStore(new JsonFileStore<List<string>>(LocalFilePath("history.json"))));
        return services;
    }

    private static string LocalFilePath(string fileName) =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AmiIptvPlayer",
            fileName);

    public static IServiceCollection AddApplication(this IServiceCollection services) =>
        ApplicationExtensions.AddApplication(services);
}
