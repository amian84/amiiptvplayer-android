using System.Net.Http;
using AmiIptvPlayer.Application.DependencyInjection;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Epg;
using AmiIptvPlayer.Infrastructure.Logging;
using AmiIptvPlayer.Infrastructure.Persistence;
using AmiIptvPlayer.Infrastructure.Playlists;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;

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
        // Las listas guardadas llevan su configuración de EPG (pauta
        // 69); el almacén recibe la configuración global anterior
        // (modo en preferencias y URL en epg-url.json) solo para
        // migrarla a la lista activa la primera vez que se leen.
        services.AddSingleton<IPlaylistStore>(provider =>
            new SavedPlaylistStore(
                provider.GetRequiredService<TimeProvider>(),
                new JsonFileStore<SavedPlaylistsFile>(LocalFilePath("playlists.json")),
                provider.GetRequiredService<IAppSettingsStore>(),
                new JsonFileStore<string>(LocalFilePath("epg-url.json"))));
        services.AddSingleton<IFavouriteStore>(_ =>
            new FavouriteStore(new JsonFileStore<List<string>>(LocalFilePath("favourites.json"))));
        services.AddSingleton<IThemeStore>(_ =>
            new ThemeStore(new JsonFileStore<ThemeChoice>(LocalFilePath("theme.json"))));
        services.AddSingleton<IHistoryStore>(_ =>
            new HistoryStore(new JsonFileStore<List<string>>(LocalFilePath("history.json"))));
        services.AddHttpClient("Epg").AddStandardResilienceHandler(handler =>
        {
            handler.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddSingleton<IXmlTvParser, XmlTvParser>();
        // Copia local de la guía y del matching por lista (pauta 69):
        // un fichero por lista en la carpeta local; los ficheros
        // únicos anteriores (epg.json / epg-matches.json) quedan como
        // legacy y se migran a la lista que los calculó.
        services.AddSingleton<IEpgGuideStore>(_ =>
            new EpgGuideStore(
                LocalFolderPath(),
                new JsonFileStore<EpgGuideFile>(LocalFilePath("epg.json"))));
        services.AddSingleton<IEpgMatchStore>(_ =>
            new EpgMatchStore(
                LocalFolderPath(),
                new JsonFileStore<EpgMatchFile>(LocalFilePath("epg-matches.json"))));
        services.AddSingleton<IEpgDiagnosticsStore>(_ =>
            new EpgDiagnosticsFileStore(LocalFilePath("epg-diagnostics.txt")));
        // Copia local de las listas guardadas (pautas 53, 67 y 70): un
        // fichero por lista en la carpeta local con el JSON que
        // exporta el catálogo de AmiIptvParser (la copia en el formato
        // propio anterior se migra sola); la política de refresco vive
        // en ChannelsViewModel, que decide cuándo descargar.
        services.AddSingleton<IPlaylistCacheStore>(_ =>
            new PlaylistCacheStore(LocalFolderPath()));
        // Registro de depuración (pauta 47): un solo fichero
        // app-debug.log, compartible desde Ajustes; solo escribe cuando
        // el interruptor está activado (por defecto desactivado).
        services.AddSingleton<ILogService>(provider =>
            new AppLogService(
                LocalFilePath("app-debug.log"),
                provider.GetRequiredService<TimeProvider>()));
        // EpgService resuelve la fuente efectiva de cada lista desde
        // su propia configuración (pauta 69).
        services.AddSingleton<IEpgService>(provider =>
            new EpgService(
                provider.GetRequiredService<IHttpClientFactory>(),
                provider.GetRequiredService<IXmlTvParser>(),
                provider.GetRequiredService<IEpgGuideStore>(),
                provider.GetRequiredService<ILogger<EpgService>>(),
                provider.GetRequiredService<ILogService>()));
        return services;
    }

    private static string LocalFolderPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AmiIptvPlayer");

    private static string LocalFilePath(string fileName) =>
        Path.Combine(LocalFolderPath(), fileName);

    public static IServiceCollection AddApplication(this IServiceCollection services) =>
        ApplicationExtensions.AddApplication(services);
}
