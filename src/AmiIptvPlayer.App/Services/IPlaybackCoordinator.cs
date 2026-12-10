using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Services;

// Coordinador único de reproducción (singleton): sabe qué canal está
// sonando, en qué reproductor y si está sonando o en pausa, para que
// nunca suenen dos canales a la vez y para reanudar al volver a una
// vista con reproductor. Es estado puro, sin depender de la UI, así
// que se puede probar sin Shell ni MediaElement.
public interface IPlaybackCoordinator
{
    PlaybackTarget ActiveTarget { get; }

    ChannelItemViewModel? CurrentChannel { get; }

    bool IsPlaying { get; }

    // Se dispara cada vez que cambia el estado (Play/Pause/Resume/
    // StopAll). Los ViewModels leen el estado del coordinador en el
    // manejador y aplican la fuente de su propio MediaElement.
    event EventHandler? PlaybackChanged;

    void Play(PlaybackTarget target, ChannelItemViewModel channel);

    void Pause(PlaybackTarget target);

    void ResumePlayback(PlaybackTarget target);

    void StopAll();
}
