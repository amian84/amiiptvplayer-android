using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Services;

// Coordinador único de reproducción (singleton): sabe qué canal está
// sonando, en qué reproductor y si está sonando o en pausa, para que
// nunca suenen dos canales a la vez y para reanudar al volver a una
// vista con reproductor. Es estado puro, sin depender de la UI, así
// que se puede probar sin Shell ni ExoPlayerView.
public interface IPlaybackCoordinator
{
    PlaybackTarget ActiveTarget { get; }

    ChannelItemViewModel? CurrentChannel { get; }

    bool IsPlaying { get; }

    // Se dispara cada vez que cambia el estado (Play/Pause/Resume/
    // StopAll). Los ViewModels leen el estado del coordinador en el
    // manejador y aplican la fuente de su propio ExoPlayerView.
    event EventHandler? PlaybackChanged;

    void Play(PlaybackTarget target, ChannelItemViewModel channel);

    void Pause(PlaybackTarget target);

    void ResumePlayback(PlaybackTarget target);

    void StopAll();

    // Sincroniza el estado con el reproductor nativo (pauta 55): los
    // botones play/pausa de los controles del PlayerView actúan
    // directamente sobre el ExoPlayer, sin pasar por el coordinador, y
    // sin este aviso el estado se desincroniza (el coordinador cree que
    // suena mientras el nativo está en pausa, o al revés, y al darle al
    // play se crean dos reproducciones). playWhenReady es la intención
    // de reproducir del ExoPlayer, no IsPlaying: durante el buffering
    // IsPlaying es false aunque nadie haya pausado.
    void ReportNativePlaybackState(PlaybackTarget target, bool playWhenReady);
}
