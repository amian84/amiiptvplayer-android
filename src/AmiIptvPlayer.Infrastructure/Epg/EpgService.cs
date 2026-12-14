using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Epg;
using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;
using Polly.Timeout;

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
//
// Pauta 71: el timeout de resiliencia cubre solo la descarga HTTP
// (cabeceras y cuerpo, que xmltv.php puede tardar en generar); el
// parseo XML y el guardado van fuera de Polly y fuera del hilo que
// llama, así aplicar una guía ya descargada nunca muere por timeout.
// Una sola descarga y una sola lectura de copia en vuelo por
// lista+fuente: las peticiones repetidas se coalescen en la misma
// tarea en vez de descargar la misma guía dos veces.
public sealed partial class EpgService : IEpgService, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly IXmlTvParser _parser;
    private readonly IEpgGuideStore _guideStore;
    private readonly ILogger<EpgService> _logger;
    private readonly ILogService _logService;
    private readonly PlaylistOptions _options;
    private readonly long _maxGuideBytes;

    // Las descargas se serializan: cambiar la configuración en
    // Ajustes mientras el enriquecimiento en segundo plano descarga no
    // debe dejar la guía de la fuente anterior escrita después que la
    // nueva.
    private readonly SemaphoreSlim _downloadLock = new(1, 1);

    // Estado compartido entre el enriquecimiento en segundo plano, la
    // Guía y Ajustes: resultado de la copia local ya resuelto en esta
    // sesión por lista+fuente y operaciones en vuelo por la misma
    // clave (id|hash de la fuente, nunca la URL). Todo acceso va bajo
    // _stateLock. Pauta 77: la guía válida ya resuelta se recuerda
    // para no releer el fichero entero en cada llamada; un resultado
    // null no se recuerda, para recoger una copia que aparezca
    // después sin reiniciar. Una descarga nueva actualiza su clave.
    private readonly object _stateLock = new();
    private readonly Dictionary<string, EpgGuide?> _cachedGuides = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<Result<EpgGuide>>> _inFlightRefreshes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<EpgGuide?>> _inFlightCachedLoads = new(StringComparer.Ordinal);

    // Última fuente pedida por lista: una descarga de una fuente ya
    // superada (encolada tras el lock mientras se cambiaba la
    // configuración) no debe sobrescribir la copia local de la
    // fuente nueva al terminar.
    private readonly Dictionary<string, string> _latestSourceByPlaylist = new(StringComparer.Ordinal);

    public EpgService(
        IHttpClientFactory httpClientFactory,
        IXmlTvParser parser,
        IEpgGuideStore guideStore,
        ILogger<EpgService> logger,
        ILogService logService,
        PlaylistOptions? options = null,
        long maxGuideBytes = XmlTvParser.MaxDecompressedBytes)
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
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxGuideBytes);
        _options = options ?? PlaylistOptions.Default;
        _maxGuideBytes = maxGuideBytes;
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

        string url = effective.Value.Trim();
        string sourceHash = EpgSource.ComputeSourceHash(url);
        string key = InFlightKey(playlist.Id, sourceHash);
        lock (_stateLock)
        {
            _latestSourceByPlaylist[playlist.Id] = sourceHash;
        }
        Task<Result<EpgGuide>> task;
        lock (_stateLock)
        {
            if (_inFlightRefreshes.TryGetValue(key, out Task<Result<EpgGuide>>? inFlight)
                && !inFlight.IsCompleted)
            {
                // Ya hay una descarga de esta lista y fuente en vuelo
                // (p. ej. el enriquecimiento y Ajustes a la vez): se
                // comparte su resultado, no se descarga otra vez.
                task = inFlight;
                _logService.LogInfo("Tiempos", $"Descarga EPG coalescida con la ya en vuelo ({uri.Host}).");
            }
            else
            {
                var completion = new TaskCompletionSource<Result<EpgGuide>>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                task = completion.Task;
                _inFlightRefreshes[key] = task;
                _ = RunRefreshAsync(key, playlist, url, uri, completion);
            }
        }

        // La descarga compartida no se cancela porque un llamante deje
        // de esperar: su token solo corta su espera.
        return await task.WaitAsync(cancellationToken);
    }

    private async Task RunRefreshAsync(
        string key,
        SavedPlaylist playlist,
        string url,
        Uri uri,
        TaskCompletionSource<Result<EpgGuide>> completion)
    {
        try
        {
            await _downloadLock.WaitAsync(CancellationToken.None);
            try
            {
                completion.TrySetResult(
                    await LoadFromUrlCoreAsync(playlist, url, uri, CancellationToken.None));
            }
            finally
            {
                _downloadLock.Release();
            }
        }
        catch (Exception ex)
        {
            completion.TrySetException(ex);
        }
        finally
        {
            lock (_stateLock)
            {
                if (_inFlightRefreshes.TryGetValue(key, out Task<Result<EpgGuide>>? current)
                    && ReferenceEquals(current, completion.Task))
                {
                    _inFlightRefreshes.Remove(key);
                }
            }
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
        string key = InFlightKey(playlist.Id, sourceHash);
        Task<EpgGuide?> task;
        lock (_stateLock)
        {
            if (_cachedGuides.TryGetValue(key, out EpgGuide? inMemory))
            {
                // Guía válida ya resuelta en esta sesión para esta
                // lista y fuente: no se vuelve a leer el fichero
                // (pauta 77).
                return inMemory;
            }

            if (_inFlightCachedLoads.TryGetValue(key, out Task<EpgGuide?>? inFlight)
                && !inFlight.IsCompleted)
            {
                task = inFlight;
            }
            else
            {
                var completion = new TaskCompletionSource<EpgGuide?>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                task = completion.Task;
                _inFlightCachedLoads[key] = task;
                _ = RunCachedLoadAsync(key, playlist, sourceHash, completion);
            }
        }

        return await task.WaitAsync(cancellationToken);
    }

    private async Task RunCachedLoadAsync(
        string key,
        SavedPlaylist playlist,
        string sourceHash,
        TaskCompletionSource<EpgGuide?> completion)
    {
        try
        {
            long started = Stopwatch.GetTimestamp();
            EpgGuide? stored;
            bool readFailed = false;
            try
            {
                stored = await _guideStore.GetAsync(playlist.Id, CancellationToken.None);
                if (stored is null || !IsFromSource(stored, sourceHash))
                {
                    // Sin copia, o copia de otra fuente: la guía
                    // única anterior aún puede ser de esta fuente y
                    // se aprovecha migrándola.
                    stored = await MigrateLegacyGuideAsync(playlist, sourceHash, CancellationToken.None)
                        ?? stored;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Un fallo leyendo la copia no propaga a los que
                // esperan ni se recuerda: se devuelve null y la
                // próxima llamada lo reintenta.
                _logService.LogWarning("EPG", $"No se pudo leer la copia local de la guía ({ex.GetType().Name}).");
                stored = null;
                readFailed = true;
            }

            // La copia solo vale si vino de la fuente que la lista
            // tiene configurada ahora: al cambiar de modo, de URL
            // custom o de URL de la lista, la guía anterior no se
            // muestra y el enriquecimiento descarga la de la fuente
            // nueva. El resultado (también el null: sin copia o de
            // otra fuente) queda recordado por lista+fuente para no
            // releer el fichero en cada llamada (pauta 77); una
            // descarga posterior lo sobrescribe. Solo un fallo de
            // lectura no se recuerda, para reintentarlo.
            EpgGuide? guide = stored is not null && IsFromSource(stored, sourceHash)
                ? stored
                : null;
            lock (_stateLock)
            {
                // Una descarga terminada mientras se leía la copia
                // deja una guía más nueva en memoria: no se pisa.
                if (!readFailed
                    && (guide is null
                        || !_cachedGuides.TryGetValue(key, out EpgGuide? current)
                        || current is null
                        || current.LoadedAt <= guide.LoadedAt))
                {
                    _cachedGuides[key] = guide;
                }
                else if (_cachedGuides.TryGetValue(key, out EpgGuide? cached) && cached is not null)
                {
                    guide = cached;
                }
            }

            _logService.LogInfo(
                "Tiempos",
                $"Copia local EPG {(guide is null ? "no encontrada" : "cargada")} en {ElapsedMilliseconds(started)} ms (lista {playlist.Name}).");
            completion.TrySetResult(guide);
        }
        catch (Exception ex)
        {
            completion.TrySetException(ex);
        }
        finally
        {
            lock (_stateLock)
            {
                if (_inFlightCachedLoads.TryGetValue(key, out Task<EpgGuide?>? current)
                    && ReferenceEquals(current, completion.Task))
                {
                    _inFlightCachedLoads.Remove(key);
                }
            }
        }
    }

    public async Task<DateTimeOffset?> GetLastUpdatedAsync(SavedPlaylist playlist, CancellationToken cancellationToken)
    {
        EpgGuide? guide = await GetCachedGuideAsync(playlist, cancellationToken);
        return guide?.LoadedAt;
    }

    private static string InFlightKey(string playlistId, string sourceHash) =>
        $"{playlistId}|{sourceHash}";

    private static bool IsFromSource(EpgGuide guide, string sourceHash) =>
        string.Equals(guide.SourceHash, sourceHash, StringComparison.Ordinal);

    private static long ElapsedMilliseconds(long startedTimestamp) =>
        (long)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;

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

        try
        {
            await _guideStore.SaveAsync(playlist.Id, legacy, cancellationToken);
            await _guideStore.ClearLegacyAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Guardar la migración es best-effort: la guía legacy se
            // sirve igual aunque no se pueda persistir su copia.
            _logService.LogWarning("EPG", $"No se pudo guardar la guía anterior migrada ({ex.GetType().Name}).");
        }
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
        long downloadStarted = Stopwatch.GetTimestamp();
        try
        {
            // Pauta 64: la descarga de la guía se comporta como la de
            // la lista, con el User-Agent configurado en esa lista.
            // Sin él (la petición salía sin User-Agent) el servidor
            // Xtream respondía HTTP 401 aunque la misma URL de
            // xmltv.php cargaba en Chrome.
            string userAgent = string.IsNullOrWhiteSpace(playlist.UserAgent)
                ? _options.DefaultUserAgent
                : playlist.UserAgent;
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            // Sin validar: es el User-Agent que el usuario configuró
            // en su lista y debe llegar al servidor tal cual, igual
            // que en la descarga de la lista.
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));

            // ResponseHeadersRead para leer el cuerpo contando
            // bytes con tope (OQ-5): sin él, HttpClient bufferiza
            // la guía entera sin límite antes de poder rechazarla.
            // La resiliencia cubre hasta las cabeceras —xmltv.php
            // puede tardar generando antes de responder— y la
            // lectura del cuerpo lleva su propio plazo total.
            using HttpResponseMessage response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                LogDownloadFailedStatus(_logger, uri.Host, (int)response.StatusCode);
                _logService.LogWarning("EPG", $"Descarga de la EPG falló ({uri.Host}) en {ElapsedMilliseconds(downloadStarted)} ms: HTTP {(int)response.StatusCode}.");
                return Result.Failure<EpgGuide>(
                    EpgErrors.DownloadFailed($"El servidor respondió HTTP {(int)response.StatusCode}."));
            }

            byte[] body = await ReadBodyCappedAsync(response, cancellationToken);
            long downloadMilliseconds = ElapsedMilliseconds(downloadStarted);

            // Parseo XML síncrono (CPU y descompresión gzip): fuera
            // del hilo que llama y fuera del timeout HTTP.
            long parseStarted = Stopwatch.GetTimestamp();
            EpgGuide parsed = await Task.Run(
                () =>
                {
                    using var stream = new MemoryStream(body);
                    return _parser.Parse(stream, cancellationToken);
                },
                cancellationToken);
            string sourceHash = EpgSource.ComputeSourceHash(url);
            EpgGuide guide = parsed with
            {
                SourceHash = sourceHash,
                SourceHost = uri.Host,
            };
            bool isLatestSource;
            lock (_stateLock)
            {
                isLatestSource = !_latestSourceByPlaylist.TryGetValue(playlist.Id, out string? latest)
                    || string.Equals(latest, sourceHash, StringComparison.Ordinal);
                _cachedGuides[InFlightKey(playlist.Id, sourceHash)] = guide;
            }

            if (isLatestSource)
            {
                try
                {
                    await _guideStore.SaveAsync(playlist.Id, guide, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Persistir es best-effort: la guía descargada y
                    // parseada se sirve y queda en memoria aunque el
                    // disco falle; no fracasa todo el refresco.
                    _logService.LogWarning("EPG", $"No se pudo guardar la copia local de la guía ({ex.GetType().Name}).");
                }
            }

            int programmeCount = guide.ProgrammesByChannel.Values.Sum(programmes => programmes.Count);
            _logService.LogInfo("Tiempos", $"EPG descargada de {uri.Host} en {downloadMilliseconds} ms ({body.Length} bytes) y parseada en {ElapsedMilliseconds(parseStarted)} ms: {guide.ProgrammesByChannel.Count} canales, {programmeCount} programas.");
            _logService.LogInfo("EPG", $"Guía descargada de {uri.Host}: {guide.ProgrammesByChannel.Count} canales, {programmeCount} programas.");
            return Result.Success(guide);
        }
        catch (TimeoutRejectedException)
        {
            // Pauta 71: el timeout de Polly es un fallo esperado de la
            // descarga, no una excepción que anule la guía ya aplicada.
            LogDownloadTimedOut(_logger, uri.Host);
            _logService.LogWarning("EPG", $"Descarga de la EPG agotó el tiempo ({uri.Host}) tras {ElapsedMilliseconds(downloadStarted)} ms.");
            return Result.Failure<EpgGuide>(
                EpgErrors.DownloadFailed($"La descarga agotó el tiempo de espera ({uri.Host})."));
        }
        catch (BrokenCircuitException)
        {
            LogDownloadFailed(_logger, uri.Host, nameof(BrokenCircuitException));
            _logService.LogWarning("EPG", $"Descarga de la EPG no intentada ({uri.Host}): el servidor no responde por ahora.");
            return Result.Failure<EpgGuide>(
                EpgErrors.DownloadFailed($"El servidor de la guía no responde por ahora ({uri.Host})."));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogDownloadTimedOut(_logger, uri.Host);
            _logService.LogWarning("EPG", $"Descarga de la EPG agotó el tiempo ({uri.Host}) tras {ElapsedMilliseconds(downloadStarted)} ms.");
            return Result.Failure<EpgGuide>(
                EpgErrors.DownloadFailed($"La descarga agotó el tiempo de espera ({uri.Host})."));
        }
        catch (HttpRequestException ex)
        {
            // Solo el host y el tipo de error: el mensaje de la
            // excepción podría llevar la URL completa, con credenciales.
            LogDownloadFailed(_logger, uri.Host, ex.GetType().Name);
            _logService.LogWarning("EPG", $"Descarga de la EPG falló ({uri.Host}) en {ElapsedMilliseconds(downloadStarted)} ms: {ex.GetType().Name}.");
            return Result.Failure<EpgGuide>(
                EpgErrors.DownloadFailed($"No se pudo conectar con el servidor de la guía ({uri.Host})."));
        }
        catch (EpgGuideTooLargeException)
        {
            // Guía que supera el tope (OQ-5): no se aplica y la
            // anterior, si la había, sigue en memoria y en copia.
            LogInvalidFormat(_logger, uri.Host, nameof(EpgGuideTooLargeException));
            _logService.LogWarning("EPG", $"La EPG de {uri.Host} supera el tamaño máximo y no se ha aplicado.");
            return Result.Failure<EpgGuide>(
                EpgErrors.DownloadFailed($"La guía EPG supera el tamaño máximo de {FormatMaxGuideBytes()} y no se ha aplicado."));
        }
        catch (InvalidDataException ex)
        {
            LogInvalidFormat(_logger, uri.Host, ex.GetType().Name);
            _logService.LogWarning("EPG", $"La EPG de {uri.Host} no es XMLTV válido.");
            return Result.Failure<EpgGuide>(EpgErrors.InvalidFormat("El documento no es XMLTV válido."));
        }
    }

    // Lee el cuerpo contando bytes: en cuanto supera el tope se
    // abandona la descarga sin haberlo bufferizado entero. El
    // plazo es el total EPG, como cuando el cuerpo iba dentro de
    // Polly (pauta 71).
    private async Task<byte[]> ReadBodyCappedAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(
            DependencyInjection.InfrastructureExtensions.EpgTotalTimeoutSeconds));
        await using Stream stream = await response.Content
            .ReadAsStreamAsync(deadline.Token)
            .ConfigureAwait(false);
        using var body = new MemoryStream();
        byte[] buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) > 0)
        {
            if (body.Length + read > _maxGuideBytes)
            {
                throw new EpgGuideTooLargeException(_maxGuideBytes);
            }

            body.Write(buffer, 0, read);
        }

        return body.ToArray();
    }

    private string FormatMaxGuideBytes() =>
        _maxGuideBytes >= 1024 * 1024
            ? $"{_maxGuideBytes / (1024 * 1024)} MB"
            : $"{_maxGuideBytes} bytes";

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
