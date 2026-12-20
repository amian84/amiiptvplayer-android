using System.Net;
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
using Polly;

namespace AmiIptvPlayer.Infrastructure.DependencyInjection;

public static class InfrastructureExtensions
{
    // Internos a propósito: solo los usan los tests (vía
    // InternalsVisibleTo); fuera del paquete AmiIptv.Core no se
    // expone ni esto ni el tipo Polly del predicado de reintento.
    // Resiliencia de la descarga EPG (pauta 71): xmltv.php puede
    // tardar generando la guía antes de responder, así que el intento
    // tiene 60 s y el total 120 s, con un solo reintento: antes el
    // estándar (total 30 s, intento 10 s, 3 reintentos) mataba la
    // descarga y reintentaba sin parar contra el servidor.
    internal const int EpgAttemptTimeoutSeconds = 60;
    internal const int EpgTotalTimeoutSeconds = 120;
    internal const int EpgMaxRetryAttempts = 1;

    // Resiliencia de la descarga de lista (decisión OQ-4 de David):
    // intento de 60 s como la EPG (un servidor Xtream puede tardar
    // generando la lista), reintentos ante fallos transitorios pero
    // nunca ante HTTP 429 (reintentar empeora el límite) y sin
    // circuit breaker (el de un servidor caído no debe bloquear otra
    // lista sana). El total es el máximo del timeout por lista
    // (300 s): el plazo real de cada lista lo impone su timeout.
    internal const int PlaylistAttemptTimeoutSeconds = 60;
    internal const int PlaylistTotalTimeoutSeconds = 300;
    internal const int PlaylistMaxRetryAttempts = 3;

    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(TimeProvider.System);
        var playlistOptions = new PlaylistOptions();
        services.AddSingleton(playlistOptions);
        // Sin timeout propio del HttpClient (por defecto 100 s):
        // mandan la resiliencia y el timeout de cada lista.
        services.AddHttpClient<IPlaylistLoader, PlaylistClientAdapter>(
                client => client.Timeout = Timeout.InfiniteTimeSpan)
            .AddResilienceHandler("Playlist", builder =>
            {
                builder
                    .AddTimeout(TimeSpan.FromSeconds(PlaylistTotalTimeoutSeconds))
                    .AddRetry(new HttpRetryStrategyOptions
                    {
                        MaxRetryAttempts = PlaylistMaxRetryAttempts,
                        ShouldHandle = arguments => ValueTask.FromResult(
                            ShouldRetryPlaylistRequest(arguments.Outcome)),
                    })
                    .AddTimeout(TimeSpan.FromSeconds(PlaylistAttemptTimeoutSeconds));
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
        // Sin timeout propio del HttpClient (por defecto 100 s, por
        // debajo del total de Polly): manda la resiliencia, que solo
        // cubre la descarga HTTP; el parseo va fuera (EpgService).
        services.AddHttpClient("Epg", client => client.Timeout = Timeout.InfiniteTimeSpan)
            .AddStandardResilienceHandler(handler =>
            {
                handler.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(EpgTotalTimeoutSeconds);
                handler.AttemptTimeout.Timeout = TimeSpan.FromSeconds(EpgAttemptTimeoutSeconds);
                handler.Retry.MaxRetryAttempts = EpgMaxRetryAttempts;
                handler.Retry.Delay = TimeSpan.FromSeconds(2);
                // La validación de Polly exige que el muestreo del
                // circuit breaker sea al menos el doble del timeout
                // por intento (60 s): 120 s.
                handler.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(EpgTotalTimeoutSeconds);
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
        // Registro de notificaciones internas (pauta 73): persistente
        // en notifications.json, con límite de entradas; solo dentro
        // de la app, nunca notificaciones de Android.
        services.AddSingleton<INotificationService>(provider =>
            new NotificationService(
                new JsonFileStore<List<AppNotification>>(LocalFilePath("notifications.json")),
                provider.GetRequiredService<TimeProvider>()));
        // EpgService resuelve la fuente efectiva de cada lista desde
        // su propia configuración (pauta 69).
        services.AddSingleton<IEpgService>(provider =>
            new EpgService(
                provider.GetRequiredService<IHttpClientFactory>(),
                provider.GetRequiredService<IXmlTvParser>(),
                provider.GetRequiredService<IEpgGuideStore>(),
                provider.GetRequiredService<ILogger<EpgService>>(),
                provider.GetRequiredService<ILogService>(),
                provider.GetRequiredService<PlaylistOptions>()));
        return services;
    }

    // Reintento de lista: fallos transitorios sí, HTTP 429 nunca
    // (el servidor ya ha pedido que paremos).
    internal static bool ShouldRetryPlaylistRequest(Outcome<HttpResponseMessage> outcome) =>
        outcome is not { Result.StatusCode: HttpStatusCode.TooManyRequests }
        && HttpClientResiliencePredicates.IsTransient(outcome);

    private static string LocalFolderPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AmiIptvPlayer");

    private static string LocalFilePath(string fileName) =>
        Path.Combine(LocalFolderPath(), fileName);

    public static IServiceCollection AddApplication(this IServiceCollection services) =>
        ApplicationExtensions.AddApplication(services);
}
