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

    public PlaybackCoordinator(ILogService? logService = null)
    {
        _logService = logService ?? NullLogService.Instance;
    }

    public PlaybackTarget ActiveTarget { get; private set; } = PlaybackTarget.None;

    public ChannelItemViewModel? CurrentChannel { get; private set; }

    public bool IsPlaying { get; private set; }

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

        IsPlaying = false;
        _logService.LogInfo("Reproducción", $"Pausa ({target}): {CurrentChannel?.Title ?? "sin canal"}.");
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ResumePlayback(PlaybackTarget target)
    {
        if (CurrentChannel is null)
        {
            return;
        }

        if (IsPlaying && ActiveTarget == target)
        {
            return;
        }

        ActiveTarget = target;
        IsPlaying = true;
        _logService.LogInfo("Reproducción", $"Reanudar ({target}): {CurrentChannel.Title}.");
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void StopAll()
    {
        if (ActiveTarget == PlaybackTarget.None && !IsPlaying)
        {
            return;
        }

        // El canal se conserva: al volver a una vista con reproductor
        // se reanuda ese mismo canal.
        ActiveTarget = PlaybackTarget.None;
        IsPlaying = false;
        _logService.LogInfo("Reproducción", "Stop: ningún canal sonando.");
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }
}
