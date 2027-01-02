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

    // Posición guardada del canal actual (pauta 51): al pausar, al
    // pasar de Inicio a pantalla completa o al revés, y al volver a
    // Inicio, un VOD sigue por donde iba. Null si no hay posición
    // que retomar (directo, canal nuevo o stop que limpia).
    TimeSpan? SavedPosition { get; }

    // Se dispara cada vez que cambia el estado (Play/Pause/Resume/
    // StopAll). Los ViewModels leen el estado del coordinador en el
    // manejador y aplican la fuente de su propio ExoPlayerView.
    event EventHandler? PlaybackChanged;

    void Play(PlaybackTarget target, ChannelItemViewModel channel);

    void Pause(PlaybackTarget target);

    void ResumePlayback(PlaybackTarget target);

    void StopAll();

    // Stop del OSD (pauta 51): para y deja ningún canal
    // seleccionado, como si no hubiera canal («Canal no
    // seleccionado» en Inicio). Distinto de StopAll, que conserva
    // el canal para reanudarlo (ciclo de vida, salir de la app).
    void StopAndClearSelection();

    // Deja el canal seleccionado en pausa en ese reproductor
    // (pauta 51): al entrar en Inicio sin autorreproducir y al
    // salir de pantalla completa a Inicio en pausa. Conserva canal
    // y posición; sin canal seleccionado no hace nada.
    void PauseOnTarget(PlaybackTarget target);

    // Traspasa lo seleccionado a otro reproductor conservando si
    // sonaba o estaba en pausa (pauta 51: salir de pantalla
    // completa a Inicio sin parar si venía sonando en línea).
    void TransferTo(PlaybackTarget target);

    // La próxima aparición de Inicio viene de salir de pantalla
    // completa (traspaso a en línea): debe conservar lo que
    // sonaba o estaba en pausa tal cual, sin aplicar el ajuste de
    // no autorreproducir al volver a Inicio, que es para cuando
    // se vuelve navegando desde otra sección. Se consume una
    // sola vez; devuelve true si había traspaso pendiente.
    bool ConsumeInlineTransfer();

    // El reproductor nativo informa de su posición (pauta 51): se
    // guarda solo si es el canal actual, para retomarla al cambiar
    // de reproductor o al volver a Inicio.
    void ReportPosition(ChannelItemViewModel channel, TimeSpan position);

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
