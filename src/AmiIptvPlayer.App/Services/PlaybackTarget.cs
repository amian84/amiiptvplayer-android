namespace AmiIptvPlayer.App.Services;

// Reproductor que está sonando: el de Inicio (en línea) o el de
// PlayerPage (pantalla completa). Solo uno puede sonar a la vez.
public enum PlaybackTarget
{
    None,
    Inline,
    Fullscreen,
}
