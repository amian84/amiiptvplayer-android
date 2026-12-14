using AmiIptvParser;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using Microsoft.Extensions.Logging;
using Polly.Timeout;

namespace AmiIptvPlayer.Infrastructure.Playlists;

// Carga de listas con el motor común de AmiIptvParser 1.1.0:
// PlaylistLoader descarga y parsea la lista y devuelve el
// PlaylistCatalog ya procesado con las opciones de la app. Cuándo
// refrescar lo decide la app; aquí solo se carga, con el User-Agent
// configurado en la lista, y el fallo de formato de la librería se
// traduce al de la aplicación. Si la lista trae timeout propio, es
// el plazo total de la descarga (reintentos incluidos): un CTS
// enlazado lo impone sobre la resiliencia general.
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

    public async Task<PlaylistCatalog> LoadAsync(Uri playlistUri, string userAgent, PlaylistCatalogOptions options, CancellationToken cancellationToken, TimeSpan? downloadTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(playlistUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);
        ArgumentNullException.ThrowIfNull(options);
        if (downloadTimeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(downloadTimeout), timeout, "El timeout de descarga debe ser positivo.");
        }

        var loader = new PlaylistLoader(_httpClient, new PlaylistClientOptions(userAgent), _logger, _timeProvider);
        using CancellationTokenSource? deadline = downloadTimeout is not null
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : null;
        deadline?.CancelAfter(downloadTimeout!.Value);
        try
        {
            return await loader.LoadAsync(playlistUri, options, deadline?.Token ?? cancellationToken);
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
        catch (OperationCanceledException) when (deadline is { IsCancellationRequested: true }
            && !cancellationToken.IsCancellationRequested)
        {
            // Venció el timeout de la lista, no canceló el llamante:
            // es un timeout de descarga, no una cancelación.
            throw new TimeoutException("La descarga de la lista agotó el tiempo de espera.");
        }
    }
}
