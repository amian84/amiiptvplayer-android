using System.Diagnostics.CodeAnalysis;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using AmiIptvPlayer.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.Infrastructure.Epg;

// Owns the EPG download/parse/cache pipeline and the configured EPG URL.
// The URL lives in its own JSON file (epg-url.json) instead of
// IAppSettingsStore, which is managed by the UI layer. Clearing the URL
// writes an empty string, which GetEpgUrlAsync reads back as "not
// configured"; JsonFileStore has no delete operation.
public sealed partial class EpgService : IEpgService
{
    private readonly HttpClient _httpClient;
    private readonly IXmlTvParser _parser;
    private readonly IEpgGuideStore _guideStore;
    private readonly JsonFileStore<string> _epgUrlStore;
    private readonly ILogger<EpgService> _logger;
    private readonly ILogService _logService;
    private EpgGuide? _cachedGuide;

    public EpgService(
        IHttpClientFactory httpClientFactory,
        IXmlTvParser parser,
        IEpgGuideStore guideStore,
        JsonFileStore<string> epgUrlStore,
        ILogger<EpgService> logger,
        ILogService logService)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(guideStore);
        ArgumentNullException.ThrowIfNull(epgUrlStore);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(logService);
        _httpClient = httpClientFactory.CreateClient("Epg");
        _parser = parser;
        _guideStore = guideStore;
        _epgUrlStore = epgUrlStore;
        _logger = logger;
        _logService = logService;
    }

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
        string? url = await GetEpgUrlAsync(cancellationToken);
        if (url is null)
        {
            return Result.Failure<EpgGuide>(EpgErrors.NotConfigured);
        }

        return await LoadFromUrlAsync(url, cancellationToken);
    }

    public async Task<Result<EpgGuide>> LoadFromUrlAsync(string url, CancellationToken cancellationToken)
    {
        if (!IsValidEpgUrl(url, out Uri? uri))
        {
            return Result.Failure<EpgGuide>(EpgErrors.InvalidUrl);
        }

        try
        {
            using HttpResponseMessage response = await _httpClient.GetAsync(
                uri,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                LogDownloadFailedStatus(_logger, uri.Host, (int)response.StatusCode);
                _logService.LogWarning("EPG", $"Descarga de la EPG falló ({uri.Host}): HTTP {(int)response.StatusCode}.");
                return Result.Failure<EpgGuide>(
                    EpgErrors.DownloadFailed($"The server returned HTTP {(int)response.StatusCode}."));
            }

            await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            EpgGuide guide = _parser.Parse(stream, cancellationToken);
            await _guideStore.SaveAsync(guide, cancellationToken);
            _cachedGuide = guide;
            _logService.LogInfo("EPG", $"Guía descargada de {uri.Host}: {guide.ProgrammesByChannel.Count} canales, {guide.ProgrammesByChannel.Values.Sum(programmes => programmes.Count)} programas.");
            return Result.Success(guide);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogDownloadTimedOut(_logger, uri.Host, ex);
            _logService.LogWarning("EPG", $"Descarga de la EPG agotó el tiempo ({uri.Host}).");
            return Result.Failure<EpgGuide>(EpgErrors.DownloadFailed("The download timed out."));
        }
        catch (HttpRequestException ex)
        {
            LogDownloadFailed(_logger, uri.Host, ex);
            _logService.LogWarning("EPG", $"Descarga de la EPG falló ({uri.Host}).", ex);
            return Result.Failure<EpgGuide>(EpgErrors.DownloadFailed(ex.Message));
        }
        catch (InvalidDataException ex)
        {
            LogInvalidFormat(_logger, uri.Host, ex);
            _logService.LogWarning("EPG", $"La EPG de {uri.Host} no es XMLTV válido.", ex);
            return Result.Failure<EpgGuide>(EpgErrors.InvalidFormat(ex.Message));
        }
    }

    public async Task<EpgGuide?> GetCachedGuideAsync(CancellationToken cancellationToken)
    {
        if (_cachedGuide is not null)
        {
            return _cachedGuide;
        }

        _cachedGuide = await _guideStore.GetAsync(cancellationToken);
        return _cachedGuide;
    }

    public async Task<DateTimeOffset?> GetLastUpdatedAsync(CancellationToken cancellationToken)
    {
        EpgGuide? guide = await GetCachedGuideAsync(cancellationToken);
        return guide?.LoadedAt;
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
    private static partial void LogDownloadTimedOut(ILogger logger, string host, Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "EPG download failed for host {Host}")]
    private static partial void LogDownloadFailed(ILogger logger, string host, Exception exception);

    [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "EPG data from host {Host} is not valid XMLTV")]
    private static partial void LogInvalidFormat(ILogger logger, string host, Exception exception);
}
