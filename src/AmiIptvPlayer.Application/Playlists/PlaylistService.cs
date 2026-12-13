using AmiIptvParser;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.Application.Playlists;

// Descarga y procesa una lista con el motor común de AmiIptvParser
// 1.1.0: el resultado es el PlaylistCatalog de la librería, ya con las
// opciones de visualización de la app aplicadas (agrupar repetidos,
// ocultar separadores, ocultar adultos) y listo para consultas por
// ventana. Cuándo refrescar lo decide la app; este servicio solo carga
// y traduce los fallos a errores en español, sin filtrar nunca la URL
// de la lista, que puede llevar credenciales.
public sealed partial class PlaylistService
{
    private readonly IPlaylistLoader _loader;
    private readonly PlaylistOptions _options;
    private readonly ILogger<PlaylistService> _logger;

    public PlaylistService(IPlaylistLoader loader, PlaylistOptions options, ILogger<PlaylistService> logger)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _loader = loader;
        _options = options;
        _logger = logger;
    }

    public Task<Result<PlaylistCatalog>> LoadAsync(Uri playlistUri, PlaylistCatalogOptions catalogOptions, CancellationToken cancellationToken) =>
        LoadCoreAsync(playlistUri, _options.DefaultUserAgent, catalogOptions, cancellationToken);

    public Task<Result<PlaylistCatalog>> LoadSavedAsync(SavedPlaylist playlist, PlaylistCatalogOptions catalogOptions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        return LoadCoreAsync(playlist.Url, playlist.UserAgent, catalogOptions, cancellationToken);
    }

    private async Task<Result<PlaylistCatalog>> LoadCoreAsync(Uri playlistUri, string userAgent, PlaylistCatalogOptions catalogOptions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlistUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);
        ArgumentNullException.ThrowIfNull(catalogOptions);

        if (!playlistUri.IsAbsoluteUri)
        {
            return Result.Failure<PlaylistCatalog>(PlaylistErrors.InvalidUrl);
        }

        try
        {
            PlaylistCatalog catalog = await _loader.LoadAsync(playlistUri, userAgent, catalogOptions, cancellationToken);
            return Result.Success(catalog);
        }
        catch (InvalidPlaylistFormatException ex)
        {
            LogInvalidPlaylist(_logger, playlistUri.Host, ex.GetType().Name);
            return Result.Failure<PlaylistCatalog>(PlaylistErrors.InvalidFormat(InvalidFormatDetail));
        }
        catch (TimeoutException ex)
        {
            // El adaptador traduce el timeout de Polly
            // (TimeoutRejectedException) a TimeoutException: es un
            // fallo esperado de la descarga, no una excepción que
            // escape a la UI.
            LogDownloadFailed(_logger, playlistUri.Host, ex.GetType().Name);
            return Result.Failure<PlaylistCatalog>(PlaylistErrors.DownloadFailed("La descarga agotó el tiempo de espera."));
        }
        catch (HttpRequestException ex)
        {
            // Incluye el circuito abierto de Polly, que el adaptador
            // traduce a HttpRequestException.
            LogDownloadFailed(_logger, playlistUri.Host, ex.GetType().Name);
            return Result.Failure<PlaylistCatalog>(PlaylistErrors.DownloadFailed(DownloadFailureDetail(ex)));
        }
        catch (OperationCanceledException ex)
        {
            LogLoadCancelled(_logger, playlistUri.Host, ex.GetType().Name);
            return cancellationToken.IsCancellationRequested
                ? Result.Failure<PlaylistCatalog>(PlaylistErrors.Cancelled)
                : Result.Failure<PlaylistCatalog>(PlaylistErrors.DownloadFailed("La descarga agotó el tiempo."));
        }
        catch (UriFormatException ex)
        {
            LogInvalidPlaylist(_logger, playlistUri.Host, ex.GetType().Name);
            return Result.Failure<PlaylistCatalog>(PlaylistErrors.InvalidFormat(InvalidFormatDetail));
        }
        catch (ArgumentException ex)
        {
            LogInvalidPlaylist(_logger, playlistUri.Host, ex.GetType().Name);
            return Result.Failure<PlaylistCatalog>(PlaylistErrors.InvalidFormat(InvalidFormatDetail));
        }
    }

    public async Task<Result<PlaylistCatalog>> LoadFromTextAsync(string text, PlaylistCatalogOptions catalogOptions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(catalogOptions);

        try
        {
            PlaylistCatalog catalog = await _loader.LoadFromTextAsync(text, catalogOptions, cancellationToken);
            return Result.Success(catalog);
        }
        catch (InvalidPlaylistFormatException ex)
        {
            LogInvalidTextPlaylist(_logger, ex.GetType().Name);
            return Result.Failure<PlaylistCatalog>(PlaylistErrors.InvalidFormat(InvalidFormatDetail));
        }
        catch (OperationCanceledException ex)
        {
            LogTextLoadCancelled(_logger, ex.GetType().Name);
            return Result.Failure<PlaylistCatalog>(PlaylistErrors.Cancelled);
        }
        catch (UriFormatException ex)
        {
            LogInvalidTextPlaylist(_logger, ex.GetType().Name);
            return Result.Failure<PlaylistCatalog>(PlaylistErrors.InvalidFormat(InvalidFormatDetail));
        }
        catch (ArgumentException ex)
        {
            LogInvalidTextPlaylist(_logger, ex.GetType().Name);
            return Result.Failure<PlaylistCatalog>(PlaylistErrors.InvalidFormat(InvalidFormatDetail));
        }
    }

    // Detalle fijo en español: el mensaje crudo de la excepción
    // podría llevar la URL de la lista con sus credenciales (Xtream
    // lleva username/password en la query) y nunca debe llegar a la
    // UI ni a los logs; solo se registra el tipo de error.
    private const string InvalidFormatDetail = "El contenido descargado no es una lista M3U válida.";

    // Detalle del fallo de descarga para la UI, en español y sin el
    // mensaje crudo de la excepción, que podría llevar la URL de la
    // lista con sus credenciales.
    private static string DownloadFailureDetail(HttpRequestException exception) =>
        exception.StatusCode is { } statusCode
            ? $"El servidor respondió HTTP {(int)statusCode}."
            : "No se pudo conectar con el servidor de la lista.";

    // Only the host and the error type are logged: playlist URLs can
    // carry credentials (Xtream user/password or signed URLs) in
    // their userinfo or query, and exception messages can embed the
    // full URL, so the exception object never reaches the logger.
    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Playlist {PlaylistHost} is not a valid M3U playlist: {ErrorType}")]
    private static partial void LogInvalidPlaylist(ILogger logger, string playlistHost, string errorType);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Playlist {PlaylistHost} could not be downloaded: {ErrorType}")]
    private static partial void LogDownloadFailed(ILogger logger, string playlistHost, string errorType);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Playlist {PlaylistHost} load was cancelled: {ErrorType}")]
    private static partial void LogLoadCancelled(ILogger logger, string playlistHost, string errorType);

    [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "The provided text is not a valid M3U playlist: {ErrorType}")]
    private static partial void LogInvalidTextPlaylist(ILogger logger, string errorType);

    [LoggerMessage(EventId = 5, Level = LogLevel.Warning, Message = "Playlist load from text was cancelled: {ErrorType}")]
    private static partial void LogTextLoadCancelled(ILogger logger, string errorType);
}
