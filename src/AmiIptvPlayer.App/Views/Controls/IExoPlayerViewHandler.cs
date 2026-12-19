namespace AmiIptvPlayer.App.Views.Controls;

// Interfaz interna del manejador del ExoPlayerView: la vista delega en
// ella sin conocer la plataforma. En Android la implementa
// ExoPlayerViewHandler (ExoPlayer + extensión FFmpeg); en otras
// plataformas no hay implementación (la app es solo Android en la v1).
internal interface IExoPlayerViewHandler
{
    void Play();

    void Pause();

    void Stop();

    // OSD propio (pauta 51): seek en VOD, elección de pista de
    // audio/subtítulos por su id opaco («grupo:pista» u «off») y
    // lectura inmediata de la posición para guardarla al salir.
    void SeekTo(TimeSpan position);

    void SelectAudioTrack(string trackId);

    void SelectSubtitleTrack(string trackId);

    (TimeSpan Position, TimeSpan Duration) GetPosition();
}
