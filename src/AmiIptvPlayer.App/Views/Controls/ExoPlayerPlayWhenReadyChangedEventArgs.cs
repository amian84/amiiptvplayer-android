namespace AmiIptvPlayer.App.Views.Controls;

// Argumentos del cambio de playWhenReady del ExoPlayerView (pauta 55):
// los botones play/pausa de los controles nativos del PlayerView actúan
// directamente sobre el ExoPlayer, sin pasar por el coordinador; este
// evento avisa a la página para sincronizar el estado único de
// reproducción con el reproductor real. PlayWhenReady es la intención
// de reproducir, no si está sonando en este instante: durante el
// buffering el reproductor no suena pero nadie lo ha pausado.
public sealed class ExoPlayerPlayWhenReadyChangedEventArgs : EventArgs
{
    public ExoPlayerPlayWhenReadyChangedEventArgs(bool playWhenReady)
    {
        PlayWhenReady = playWhenReady;
    }

    public bool PlayWhenReady { get; }
}
