using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Views.Controls;

// Pistas de audio y subtítulos del stream (pauta 51), ya
// etiquetadas en español por el manejador, para la rueda de
// configuración del OSD. Los subtítulos incluyen «Desactivados»
// como primera opción si hay alguna pista de texto.
public sealed class ExoPlayerTracksChangedEventArgs : EventArgs
{
    public ExoPlayerTracksChangedEventArgs(
        IReadOnlyList<PlayerTrackOption> audioTracks,
        IReadOnlyList<PlayerTrackOption> subtitleTracks)
    {
        ArgumentNullException.ThrowIfNull(audioTracks);
        ArgumentNullException.ThrowIfNull(subtitleTracks);
        AudioTracks = audioTracks;
        SubtitleTracks = subtitleTracks;
    }

    public IReadOnlyList<PlayerTrackOption> AudioTracks { get; }

    public IReadOnlyList<PlayerTrackOption> SubtitleTracks { get; }
}
