using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Themes;
using Microsoft.Extensions.DependencyInjection;

namespace AmiIptvPlayer.Application.DependencyInjection;

public static class ApplicationExtensions
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<PlaylistService>();
        services.AddSingleton<ThemeService>();
        return services;
    }
}
