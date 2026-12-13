using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Epg;
using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.Infrastructure.Epg;

// Descarga, parseo y copia local de la guía EPG, por lista (pauta 69):
// cada lista guardada lleva su configuración (por defecto, la guía
// del servidor de esa lista derivada de su URL; custom, la URL escrita
// para esa lista) y su copia local de la guía. Al cambiar de lista
// activa se usa la EPG de esa lista sin redescargar si hay copia de su
// fuente. La URL derivada lleva credenciales: nunca va a logs ni a la
// UI, solo su host y su hash, que es lo que identifica si una copia
// sigue siendo de la fuente configurada. La guía única anterior a la
// pauta 69 se aprovecha si es de la fuente de la lista que la pide:
// se migra a la copia de esa lista y la única se vacía.
public sealed partial class EpgService : IEpgService, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly IXmlTvParser _parser;
    private readonly IEpgGuideStore _guideStore;
    private readonly ILogger<EpgService> _logger;
    private readonly ILogService _logService;

    // Las descargas se serializan: cambiar la configuración en
    // Ajustes mientras el enriquecimiento en segundo plano descarga no
    // debe dejar la guía de la fuente anterior escrita después que la
    // nueva.
    private readonly SemaphoreSlim _downloadLock = new(1, 1);

    // Guías ya cargadas en esta sesión, por lista: la Guía y el
    // enriquecimiento las tienen sin releer el fichero.
    private readonly Dictionary<string, EpgGuide> _cachedGuides = new(StringComparer.Ordinal);

    public EpgService(
        IHttpClientFactory httpClientFactory,
        IXmlTvParser parser,
        IEpgGuideStore guideStore,
        ILogger<EpgService> logger,
        ILogService logService)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(guideStore);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(logService);
        _httpClient = httpClientFactory.CreateClient("Epg");
        _parser = parser;
        _guideStore = guideStore;
        _logger = logger;
        _logService = logService;
    }

    public void Dispose() => _downloadLock.Dispose();

    public async Task<Result<EpgGuide>> RefreshAsync(SavedPlaylist playlist, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        Result<string> effective = ResolveEffectiveEpgUrl(playlist);
        if (effective is not { IsSuccess: true, Value: not null })
        {
            // Sin fuente disponible no se descarga nada: en modo por
            // defecto sin datos Xtream en la lista, y en custom sin URL
            // escrita para esa lista, la guía queda sin cargar.
            DomainError error = effective.DomainError ?? EpgErrors.NotConfigured;
            _logService.LogWarning("EPG", error.Message);
            return Result.Failure<EpgGuide>(error);
        }

        if (!IsValidEpgUrl(effective.Value, out Uri? uri))
        {
            return Result.Failure<EpgGuide>(EpgErrors.InvalidUrl);
        }

        await _downloadLock.WaitAsync(cancellationToken);
        try
        {
            return await LoadFromUrlCoreAsync(playlist, effective.Value.Trim(), uri, cancellationToken);
        }
        finally
        {
            _downloadLock.Release();
        }
    }

    public async Task<EpgGuide?> GetCachedGuideAsync(SavedPlaylist playlist, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        Result<string> effective = ResolveEffectiveEpgUrl(playlist);
        if (effective is not { IsSuccess: true, Value: not null })
        {
            return null;
        }

        string sourceHash = EpgSource.ComputeSourceHash(effective.Value);
        if (!_cachedGuides.TryGetValue(playlist.Id, out EpgGuide? guide))
        {
            guide = await _guideStore.GetAsync(playlist.Id, cancellationToken);
            if (guide is null)
            {
                guide = await MigrateLegacyGuideAsync(playlist, sourceHash, cancellationToken);
            }

            if (guide is not null)
            {
                _cachedGuides[playlist.Id] = guide;
            }
        }

        // La copia solo vale si vino de la fuente que la lista tiene
        // configurada ahora: al cambiar de modo, de URL custom o de
        // URL de la lista, la guía anterior no se muestra y el
        // enriquecimiento descarga la de la fuente nueva.
        return guide is not null
            && string.Equals(guide.SourceHash, sourceHash, StringComparison.Ordinal)
            ? guide
            : null;
    }

    public async Task<DateTimeOffset?> GetLastUpdatedAsync(SavedPlaylist playlist, CancellationToken cancellationToken)
    {
        EpgGuide? guide = await GetCachedGuideAsync(playlist, cancellationToken);
        return guide?.LoadedAt;
    }

    // La guía única anterior a la pauta 69 se aprovecha si es de la
    // fuente de esta lista: pasa a ser su copia local y la única se
    // vacía, para que otra lista no la herede por error.
    private async Task<EpgGuide?> MigrateLegacyGuideAsync(
        SavedPlaylist playlist,
        string sourceHash,
        CancellationToken cancellationToken)
    {
        EpgGuide? legacy = await _guideStore.GetLegacyAsync(cancellationToken);
        if (legacy is null
            || !string.Equals(legacy.SourceHash, sourceHash, StringComparison.Ordinal))
        {
            return null;
        }

        await _guideStore.SaveAsync(playlist.Id, legacy, cancellationToken);
        await _guideStore.ClearLegacyAsync(cancellationToken);
        _logService.LogInfo("EPG", $"Guía EPG anterior aprovechada para la lista {playlist.Name}.");
        return legacy;
    }

    // URL efectiva según la configuración de la lista: custom, la
    // escrita para esa lista; por defecto, la derivada de su URL.
    // Nunca sale de este servicio hacia la UI ni a los logs.
    private static Result<string> ResolveEffectiveEpgUrl(SavedPlaylist playlist)
    {
        if (EpgSource.ModeFor(playlist) == EpgSourceMode.Custom)
        {
            string? customUrl = EpgSource.CustomUrlFor(playlist);
            return customUrl is null
                ? Result.Failure<string>(EpgErrors.NotConfigured)
                : Result.Success(customUrl);
        }

        string? derivedUrl = EpgSource.DeriveDefaultUrl(playlist.Url);
        return derivedUrl is null
            ? Result.Failure<string>(EpgErrors.DefaultNotAvailable)
            : Result.Success(derivedUrl);
    }

    private async Task<Result<EpgGuide>> LoadFromUrlCoreAsync(
        SavedPlaylist playlist,
        string url,
        Uri uri,
        CancellationToken cancellationToken)
    {
        try
        {
            // Pauta 64: la descarga de la guía se comporta como la de
            // la lista, con el User-Agent configurado en esa lista.
            // Sin él (la petición salía sin User-Agent) el servidor
            // Xtream respondía HTTP 401 aunque la misma URL de
            // xmltv.php cargaba en Chrome.
            string userAgent = string.IsNullOrWhiteSpace(playlist.UserAgent)
                ? PlaylistOptions.Default.DefaultUserAgent
                : playlist.UserAgent;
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
            await _guideStore.SaveAsync(playlist.Id, guide, cancellationToken);
            _cachedGuides[playlist.Id] = guide;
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
