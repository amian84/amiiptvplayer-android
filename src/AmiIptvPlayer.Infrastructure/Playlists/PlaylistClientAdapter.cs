using AmiIptvParser;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace AmiIptvPlayer.Infrastructure.Playlists;

// Carga de listas con el motor común de AmiIptvParser 1.1.0:
// PlaylistLoader descarga y parsea la lista (o parsea el texto) y
// devuelve el PlaylistCatalog ya procesado con las opciones de la
// app. Cuándo refrescar lo decide la app; aquí solo se carga, con el
// User-Agent configurado en la lista, y el fallo de formato de la
// librería se traduce al de la aplicación.
public sealed class PlaylistClientAdapter : IPlaylistLoader
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<PlaylistLoader> _logger;
    private readonly TimeProvider _timeProvider;

    public PlaylistClientAdapter(HttpClient httpClient, ILogger<PlaylistLoader> logger, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(logger);
        _httpClient = httpClient;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<PlaylistCatalog> LoadAsync(Uri playlistUri, string userAgent, PlaylistCatalogOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlistUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);
        ArgumentNullException.ThrowIfNull(options);
        var loader = new PlaylistLoader(_httpClient, new PlaylistClientOptions(userAgent), _logger, _timeProvider);
        try
        {
            return await loader.LoadAsync(playlistUri, options, cancellationToken);
        }
        catch (PlaylistFormatException ex)
        {
            throw new InvalidPlaylistFormatException(ex.Message, ex);
        }
        catch (TimeoutRejectedException)
        {
            // La resiliencia (Polly) vive en esta capa: el timeout se
            // traduce a TimeoutException para que la aplicación lo
            // trate como fallo esperado sin depender de Polly. Sin
            // excepción interna: su mensaje podría llevar la URL.
            throw new TimeoutException("La descarga de la lista agotó el tiempo de espera.");
        }
        catch (BrokenCircuitException)
        {
            throw new HttpRequestException("El servidor de la lista no responde por ahora.");
        }
    }

    public Task<PlaylistCatalog> LoadFromTextAsync(string text, PlaylistCatalogOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            M3uPlaylist playlist = M3uParser.Parse(text);
            return Task.FromResult(new PlaylistCatalog(playlist, options, _timeProvider.GetUtcNow()));
        }
        catch (PlaylistFormatException ex)
        {
            throw new InvalidPlaylistFormatException(ex.Message, ex);
        }
    }
}
