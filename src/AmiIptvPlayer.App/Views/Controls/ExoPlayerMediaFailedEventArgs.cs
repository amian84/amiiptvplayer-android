namespace AmiIptvPlayer.App.Views.Controls;

// Argumentos del fallo de reproducción del ExoPlayerView: el detalle
// técnico (mensaje de ExoPlayer) va a logs; la UI muestra siempre el
// mensaje único en español de PlayerViewModel.
public sealed class ExoPlayerMediaFailedEventArgs : EventArgs
{
    public ExoPlayerMediaFailedEventArgs(string? errorMessage)
    {
        ErrorMessage = errorMessage;
    }

    public string? ErrorMessage { get; }
}
