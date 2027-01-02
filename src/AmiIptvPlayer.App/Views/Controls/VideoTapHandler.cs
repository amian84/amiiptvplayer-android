using AmiIptvPlayer.App.Services;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views.Controls;

// Toques sobre el vídeo (decisión de David del 2027-01-01):
// un toque enseña/oculta el OSD y el doble toque en el lado
// derecho avanza y en el izquierdo retrocede el intervalo
// configurado en Ajustes. El toque simple se retrasa la
// ventana del doble para no enseñar/ocultar el OSD cuando lo
// que se quería era avanzar: si llega el segundo toque en el
// mismo lado, el simple se cancela y salta el seek.
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The pending CancellationTokenSource is disposed when the single tap runs or is cancelled by the double tap; the owning page is transient.")]
public sealed class VideoTapHandler
{
    public static readonly TimeSpan DoubleTapWindow = TimeSpan.FromMilliseconds(350);

    private readonly Action _singleTap;
    private readonly Func<bool, Task> _doubleTap;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private CancellationTokenSource? _pendingSingleTap;
    private bool _pendingIsRightSide;
    private DateTimeOffset _pendingAt;

    public VideoTapHandler(
        Action singleTap,
        Func<bool, Task> doubleTap,
        ILogger logger,
        TimeProvider? timeProvider = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(singleTap);
        ArgumentNullException.ThrowIfNull(doubleTap);
        ArgumentNullException.ThrowIfNull(logger);
        _singleTap = singleTap;
        _doubleTap = doubleTap;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _delay = delay ?? Task.Delay;
    }

    public void OnTap(bool isRightSide)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (_pendingSingleTap is not null
            && _pendingIsRightSide == isRightSide
            && now - _pendingAt <= DoubleTapWindow)
        {
            _pendingSingleTap.Cancel();
            _pendingSingleTap.Dispose();
            _pendingSingleTap = null;
            _ = SafeFireAndForget.RunAsync(_doubleTap(isRightSide), _logger);
            return;
        }

        // Toque en el otro lado o fuera de ventana: el simple
        // pendiente se cumple ya y este empieza su ventana.
        FlushPendingSingleTap();
        _pendingIsRightSide = isRightSide;
        _pendingAt = now;
        _pendingSingleTap = new CancellationTokenSource();
        _ = SafeFireAndForget.RunAsync(
            RunPendingSingleTapAsync(_pendingSingleTap.Token),
            _logger);
    }

    private void FlushPendingSingleTap()
    {
        if (_pendingSingleTap is null)
        {
            return;
        }

        _pendingSingleTap.Cancel();
        _pendingSingleTap.Dispose();
        _pendingSingleTap = null;
        _singleTap();
    }

    private async Task RunPendingSingleTapAsync(CancellationToken cancellationToken)
    {
        await _delay(DoubleTapWindow, cancellationToken);
        _pendingSingleTap?.Dispose();
        _pendingSingleTap = null;
        _singleTap();
    }
}
