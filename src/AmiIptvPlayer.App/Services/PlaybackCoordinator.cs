using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.App.Services;

// Estado único de reproducción: un solo canal sonando en un solo
// reproductor. Reproducir en un reproductor para el anterior; pausar
// conserva el canal para reanudarlo; StopAll para todo pero conserva
// el canal para reanudarlo al volver a una vista con reproductor.
public sealed class PlaybackCoordinator : IPlaybackCoordinator
{
    private readonly ILogService _logService;

    // Traspaso de pantalla completa a Inicio pendiente de que
    // Inicio aparezca: esa aparición conserva sonando/en pausa
    // tal cual, sin el ajuste de no autorreproducir al volver
    // navegando desde otra sección (aclaración de David en la
    // prueba en el móvil de la PR #7).
    private bool _inlineTransferPending;

    public PlaybackCoordinator(ILogService? logService = null)
    {
        _logService = logService ?? NullLogService.Instance;
    }

    public PlaybackTarget ActiveTarget { get; private set; } = PlaybackTarget.None;

    public ChannelItemViewModel? CurrentChannel { get; private set; }

    public bool IsPlaying { get; private set; }

    public TimeSpan? SavedPosition { get; private set; }

    public event EventHandler? PlaybackChanged;

    public void Play(PlaybackTarget target, ChannelItemViewModel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (target == PlaybackTarget.None)
        {
            throw new ArgumentOutOfRangeException(nameof(target), target, "Playback requires a target.");
        }

        // El mismo canal ya está sonando en este reproductor: no se
        // re-emite el cambio (un segundo Play no reinicia el stream ni
        // deja dos reproducciones; p. ej. doble toque en el mismo canal).
        if (IsPlaying && ActiveTarget == target && CurrentChannel == channel)
        {
            return;
        }

        if (CurrentChannel != channel)
        {
            // Canal nuevo: la posición guardada era del anterior.
            SavedPosition = null;
        }

        _inlineTransferPending = false;
        CurrentChannel = channel;
        ActiveTarget = target;
        IsPlaying = true;
        _logService.LogInfo("Reproducción", $"Play ({target}): {channel.Title}.");
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pause(PlaybackTarget target)
    {
        if (ActiveTarget != target || !IsPlaying)
        {
            return;
        }

        _inlineTransferPending = false;
        IsPlaying = false;
        _logService.LogInfo("Reproducción", $"Pausa ({target}): {CurrentChannel?.Title ?? "sin canal"}.");
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ResumePlayback(PlaybackTarget target)
    {
        // Misma guarda que Play: reanudar hacia None dejaría el estado
        // incoherente (IsPlaying true sin reproductor activo, ambos
        // ViewModels vaciando su fuente).
        if (target == PlaybackTarget.None)
        {
            throw new ArgumentOutOfRangeException(nameof(target), target, "Playback requires a target.");
        }

        if (CurrentChannel is null)
        {
            return;
        }

        if (IsPlaying && ActiveTarget == target)
        {
            return;
        }

        _inlineTransferPending = false;
        ActiveTarget = target;
        IsPlaying = true;
        _logService.LogInfo("Reproducción", $"Reanudar ({target}): {CurrentChannel.Title}.");
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    // El reproductor nativo ha cambiado su playWhenReady (botones de
    // los controles del PlayerView, pauta 55): se refleja en el estado
    // único para que coordinador y ExoPlayer nunca discrepen. Pausa
    // nativa mientras este reproductor es el activo y suena: pausa del
    // coordinador (que además pausa el nativo por el binding IsPlaying,
    // sin efecto porque ya está pausado). Play nativo con el canal en
    // pausa en este reproductor (o parado del todo, p. ej. tras salir de
    // la app): reanudación del coordinador. Play nativo en el
    // reproductor que NO es el activo se ignora: el binding IsPlaying
    // de esa vista es false y su manejador lo vuelve a pausar, así nunca
    // suenan dos a la vez. Sin canal no hay nada que sincronizar.
    public void ReportNativePlaybackState(PlaybackTarget target, bool playWhenReady)
    {
        if (target == PlaybackTarget.None || CurrentChannel is null)
        {
            return;
        }

        if (!playWhenReady)
        {
            Pause(target);
            return;
        }

        if (!IsPlaying && (ActiveTarget == target || ActiveTarget == PlaybackTarget.None))
        {
            ResumePlayback(target);
        }
    }

    public void StopAll()
    {
        if (ActiveTarget == PlaybackTarget.None && !IsPlaying)
        {
            return;
        }

        // El canal se conserva: al volver a una vista con reproductor
        // se reanuda ese mismo canal.
        _inlineTransferPending = false;
        ActiveTarget = PlaybackTarget.None;
        IsPlaying = false;
        _logService.LogInfo("Reproducción", "Stop: ningún canal sonando.");
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    // Stop del OSD (pauta 51): ningún canal seleccionado. Los
    // ViewModels vacían su fuente y Inicio enseña «Canal no
    // seleccionado»; la posición guardada también se va.
    public void StopAndClearSelection()
    {
        if (CurrentChannel is null && ActiveTarget == PlaybackTarget.None && !IsPlaying)
        {
            return;
        }

        _inlineTransferPending = false;
        CurrentChannel = null;
        ActiveTarget = PlaybackTarget.None;
        IsPlaying = false;
        SavedPosition = null;
        _logService.LogInfo("Reproducción", "Stop: ningún canal seleccionado.");
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    // Seleccionado en pausa en ese reproductor (pauta 51): entrar
    // en Inicio no autorreproduce por defecto, se queda en pausa
    // por donde iba hasta que el usuario dé al play o elija otra
    // cosa desde Inicio.
    public void PauseOnTarget(PlaybackTarget target)
    {
        if (target == PlaybackTarget.None)
        {
            throw new ArgumentOutOfRangeException(nameof(target), target, "Playback requires a target.");
        }

        if (CurrentChannel is null)
        {
            return;
        }

        if (ActiveTarget == target && !IsPlaying)
        {
            return;
        }

        _inlineTransferPending = false;
        ActiveTarget = target;
        IsPlaying = false;
        _logService.LogInfo("Reproducción", $"En pausa ({target}): {CurrentChannel.Title}.");
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    // Traspaso entre reproductores conservando sonando/en pausa y
    // la posición (pauta 51): salir de pantalla completa a Inicio
    // no para lo que venía sonando. Al traspasar a en línea queda
    // marcada la vuelta de pantalla completa para que la
    // aparición de Inicio conserve el estado tal cual.
    public void TransferTo(PlaybackTarget target)
    {
        if (target == PlaybackTarget.None)
        {
            throw new ArgumentOutOfRangeException(nameof(target), target, "Playback requires a target.");
        }

        if (CurrentChannel is null || ActiveTarget == target)
        {
            return;
        }

        _inlineTransferPending = target == PlaybackTarget.Inline
            && ActiveTarget == PlaybackTarget.Fullscreen;
        ActiveTarget = target;
        _logService.LogInfo(
            "Reproducción",
            $"Traspaso a {target} ({(IsPlaying ? "sonando" : "en pausa")}): {CurrentChannel.Title}.");
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool ConsumeInlineTransfer()
    {
        bool pending = _inlineTransferPending;
        _inlineTransferPending = false;
        return pending;
    }

    public void ReportPosition(ChannelItemViewModel channel, TimeSpan position)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (CurrentChannel != channel || position < TimeSpan.Zero)
        {
            return;
        }

        SavedPosition = position;
    }
}
