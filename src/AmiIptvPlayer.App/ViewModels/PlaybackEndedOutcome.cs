namespace AmiIptvPlayer.App.ViewModels;

// Qué pasó al terminar un VOD (pauta 51 y decisiones de David en
// la revisión de la PR #7): siguiente capítulo automático, pausa
// al final (episodio con siguiente y automático desactivado, o
// directo) o stop con deselección (película terminada o último
// episodio sin siguiente). Ignored: mientras se resolvía, el
// usuario ya puso otra cosa y no se toca su elección.
public enum PlaybackEndedOutcome
{
    AdvancedToNextEpisode,
    PausedAtEnd,
    StoppedAndCleared,
    Ignored,
}
