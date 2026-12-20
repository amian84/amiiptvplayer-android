namespace AmiIptvPlayer.App.Views.Controls;

// Posición y duración del stream (pauta 51), para la barra de
// progreso del OSD en VOD y para guardar por dónde iba. En
// directo la duración no es útil y el OSD enseña «EN VIVO».
public sealed class ExoPlayerPositionChangedEventArgs : EventArgs
{
    public ExoPlayerPositionChangedEventArgs(TimeSpan position, TimeSpan duration)
    {
        Position = position;
        Duration = duration;
    }

    public TimeSpan Position { get; }

    public TimeSpan Duration { get; }
}
