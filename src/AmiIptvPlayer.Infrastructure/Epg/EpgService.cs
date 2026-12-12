using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Epg;
using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using AmiIptvPlayer.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.Infrastructure.Epg;

// Owns the EPG download/parse/cache pipeline and resolves the
// effective EPG source (pauta 60): in custom mode the URL written by
// the user (its own JSON file, epg-url.json; clearing it writes an
// empty string, which GetEpgUrlAsync reads back as "not configured"),
// and in default mode the xmltv.php URL derived from the active
// playlist. The derived URL carries credentials, so it is never
// logged or shown: only its host is logged and only its hash is kept
// with the cached guide, to tell whether the cache still belongs to
// the current source after switching mode or active playlist.
public sealed partial class EpgService : IEpgService, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly IXmlTvParser _parser;
    private readonly IEpgGuideStore _guideStore;
    private readonly JsonFileStore<string> _epgUrlStore;
    private readonly IAppSettingsStore _appSettingsStore;
    private readonly IPlaylistStore _playlistStore;
    private readonly ILogger<EpgService> _logger;
    private readonly ILogService _logService;

    // Las descargas se serializan: cambiar de modo en Ajustes mientras
    // el enriquecimiento en segundo plano descarga no debe dejar la
    // guía de la fuente anterior escrita después que la nueva.
    private readonly SemaphoreSlim _downloadLock = new(1, 1);
    private EpgGuide? _cachedGuide;

    public EpgService(
        IHttpClientFactory httpClientFactory,
        IXmlTvParser parser,
        IEpgGuideStore guideStore,
        JsonFileStore<string> epgUrlStore,
        IAppSettingsStore appSettingsStore,
        IPlaylistStore playlistStore,
        ILogger<EpgService> logger,
        ILogService logService)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(guideStore);
        ArgumentNullException.ThrowIfNull(epgUrlStore);
        ArgumentNullException.ThrowIfNull(appSettingsStore);
        ArgumentNullException.ThrowIfNull(playlistStore);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(logService);
        _httpClient = httpClientFactory.CreateClient("Epg");
        _parser = parser;
        _guideStore = guideStore;
        _epgUrlStore = epgUrlStore;
        _appSettingsStore = appSettingsStore;
        _playlistStore = playlistStore;
        _logger = logger;
        _logService = logService;
    }

    public void Dispose() => _downloadLock.Dispose();

    // URL custom escrita por el usuario. En modo por defecto no se usa
    // para descargar, pero se conserva para cuando se vuelva a custom.
    public async Task<string?> GetEpgUrlAsync(CancellationToken cancellationToken)
    {
        string? url = await _epgUrlStore.ReadAsync(cancellationToken);
        return string.IsNullOrWhiteSpace(url) ? null : url.Trim();
    }

    public async Task<Result> SaveEpgUrlAsync(string? url, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            await _epgUrlStore.WriteAsync(string.Empty, cancellationToken);
            return Result.Success();
        }

        if (!IsValidEpgUrl(url.Trim(), out _))
        {
            return Result.Failure(EpgErrors.InvalidUrl);
        }

        await _epgUrlStore.WriteAsync(url.Trim(), cancellationToken);
        return Result.Success();
    }

    public async Task<Result<EpgGuide>> RefreshAsync(CancellationToken cancellationToken)
    {
        Result<string> effective = await ResolveEffectiveEpgUrlAsync(cancellationToken);
        if (effective is not { IsSuccess: true, Value: not null })
        {
            // Sin fuente disponible no se descarga nada: en modo por
            // defecto sin lista activa o sin datos Xtream, y en custom
            // sin URL escrita, la guía queda sin cargar.
            DomainError error = effective.DomainError ?? EpgErrors.NotConfigured;
            _logService.LogWarning("EPG", error.Message);
            return Result.Failure<EpgGuide>(error);
        }

        return await LoadFromUrlAsync(effective.Value, cancellationToken);
    }

    public async Task<Result<EpgGuide>> LoadFromUrlAsync(string url, CancellationToken cancellationToken)
    {
        if (!IsValidEpgUrl(url, out Uri? uri))
        {
            return Result.Failure<EpgGuide>(EpgErrors.InvalidUrl);
        }

        await _downloadLock.WaitAsync(cancellationToken);
        try
        {
            return await LoadFromUrlCoreAsync(url.Trim(), uri, cancellationToken);
        }
        finally
        {
            _downloadLock.Release();
        }
    }

    public async Task<EpgGuide?> GetCachedGuideAsync(CancellationToken cancellationToken)
    {
        Result<string> effective = await ResolveEffectiveEpgUrlAsync(cancellationToken);
        if (effective is not { IsSuccess: true, Value: not null })
        {
            return null;
        }

        _cachedGuide ??= await _guideStore.GetAsync(cancellationToken);
        if (_cachedGuide is null)
        {
            return null;
        }

        // La caché solo vale si vino de la fuente actual: al cambiar de
        // modo o de lista activa, la guía anterior no se muestra y el
        // enriquecimiento descarga la de la fuente nueva.
        return string.Equals(
            _cachedGuide.SourceHash,
            EpgSource.ComputeSourceHash(effective.Value),
            StringComparison.Ordinal)
            ? _cachedGuide
            : null;
    }

    public async Task<DateTimeOffset?> GetLastUpdatedAsync(CancellationToken cancellationToken)
    {
        EpgGuide? guide = await GetCachedGuideAsync(cancellationToken);
        return guide?.LoadedAt;
    }

    // URL efectiva según el modo: custom, la escrita; por defecto, la
    // derivada de la lista activa. Nunca sale de este servicio hacia
    // la UI ni a los logs.
    private async Task<Result<string>> ResolveEffectiveEpgUrlAsync(CancellationToken cancellationToken)
    {
        EpgSourceMode mode = await _appSettingsStore.GetEpgSourceModeAsync(cancellationToken);
        if (mode == EpgSourceMode.Custom)
        {
            string? customUrl = await GetEpgUrlAsync(cancellationToken);
            return customUrl is null
                ? Result.Failure<string>(EpgErrors.NotConfigured)
                : Result.Success(customUrl);
        }

        SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);
        string? derivedUrl = EpgSource.DeriveDefaultUrl(active?.Url);
        return derivedUrl is null
            ? Result.Failure<string>(EpgErrors.DefaultNotAvailable)
            : Result.Success(derivedUrl);
    }

    private async Task<Result<EpgGuide>> LoadFromUrlCoreAsync(
        string url,
        Uri uri,
        CancellationToken cancellationToken)
    {
        try
        {
            // Pauta 64: la descarga de la guía se comporta como la de
            // la lista, con el User-Agent configurado en la lista
            // activa. Sin él (la petición salía sin User-Agent) el
            // servidor Xtream respondía HTTP 401 aunque la misma URL
            // de xmltv.php cargaba en Chrome. Sin lista activa se usa
            // el User-Agent por defecto de la app.
            SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);
            string userAgent = string.IsNullOrWhiteSpace(active?.UserAgent)
                ? PlaylistOptions.Default.DefaultUserAgent
                : active.UserAgent;
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            // Sin validar: es el User-Agent que el usuario configuró
            // en su lista y debe llegar al servidor tal cual, igual
            // que en la descarga de la lista.
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
            using HttpResponseMessage response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                LogDownloadFailedStatus(_logger, uri.Host, (int)response.StatusCode);
                _logService.LogWarning("EPG", $"Descarga de la EPG falló ({uri.Host}): HTTP {(int)response.StatusCode}.");
                return Result.Failure<EpgGuide>(
                    EpgErrors.DownloadFailed($"El servidor respondió HTTP {(int)response.StatusCode}."));
            }

            await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            EpgGuide parsed = _parser.Parse(stream, cancellationToken);
            EpgGuide guide = parsed with
            {
                SourceHash = EpgSource.ComputeSourceHash(url),
                SourceHost = uri.Host,
            };
            await _guideStore.SaveAsync(guide, cancellationToken);
            _cachedGuide = guide;
            _logService.LogInfo("EPG", $"Guía descargada de {uri.Host}: {guide.ProgrammesByChannel.Count} canales, {guide.ProgrammesByChannel.Values.Sum(programmes => programmes.Count)} programas.");
            return Result.Success(guide);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogDownloadTimedOut(_logger, uri.Host);
            _logService.LogWarning("EPG", $"Descarga de la EPG agotó el tiempo ({uri.Host}).");
            return Result.Failure<EpgGuide>(EpgErrors.DownloadFailed("La descarga agotó el tiempo."));
        }
        catch (HttpRequestException ex)
        {
            // Solo el host y el tipo de error: el mensaje de la
            // excepción podría llevar la URL completa, con credenciales.
            LogDownloadFailed(_logger, uri.Host, ex.GetType().Name);
            _logService.LogWarning("EPG", $"Descarga de la EPG falló ({uri.Host}): {ex.GetType().Name}.");
            return Result.Failure<EpgGuide>(EpgErrors.DownloadFailed("No se pudo conectar con el servidor de la guía."));
        }
        catch (InvalidDataException ex)
        {
            LogInvalidFormat(_logger, uri.Host, ex.GetType().Name);
            _logService.LogWarning("EPG", $"La EPG de {uri.Host} no es XMLTV válido.");
            return Result.Failure<EpgGuide>(EpgErrors.InvalidFormat("El documento no es XMLTV válido."));
        }
    }

    private static bool IsValidEpgUrl(string? url, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? parsed))
        {
            return false;
        }

        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    // Only the host is logged: EPG URLs can carry credentials or signed
    // tokens in their userinfo or query.
    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "EPG download failed for host {Host}: HTTP {StatusCode}")]
    private static partial void LogDownloadFailedStatus(ILogger logger, string host, int statusCode);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "EPG download timed out for host {Host}")]
    private static partial void LogDownloadTimedOut(ILogger logger, string host);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "EPG download failed for host {Host}: {ErrorType}")]
    private static partial void LogDownloadFailed(ILogger logger, string host, string errorType);

    [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "EPG data from host {Host} is not valid XMLTV: {ErrorType}")]
    private static partial void LogInvalidFormat(ILogger logger, string host, string errorType);
}
