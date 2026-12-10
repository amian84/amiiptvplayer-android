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

    void SeekTo(TimeSpan position);

    TimeSpan GetPosition();

    TimeSpan GetDuration();
}
