using AmiIptvPlayer.App.Services;
using CommunityToolkit.Maui.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// Reproductor a pantalla completa: reproduce un único canal, sin lista de
// canales (esa vista no existe: al tocar un canal se abre directamente aquí).
// La reproducción se coordina con el reproductor en línea de Inicio a través
// de IPlaybackCoordinator: solo uno de los dos suena a la vez.
public sealed partial class PlayerViewModel : ObservableObject
{
    private readonly IPlaybackCoordinator _playbackCoordinator;
    private readonly ILogger<PlayerViewModel> _logger;

    public PlayerViewModel(IPlaybackCoordinator playbackCoordinator, ILogger<PlayerViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(playbackCoordinator);
        ArgumentNullException.ThrowIfNull(logger);
        _playbackCoordinator = playbackCoordinator;
        _logger = logger;
        _playbackCoordinator.PlaybackChanged += OnPlaybackChanged;
    }

    [ObservableProperty]
    private ChannelItemViewModel? _currentChannel;

    [ObservableProperty]
    private MediaSource? _currentSource;

    [ObservableProperty]
    private string? _nowPlaying;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _hasError;

    public Task PlayChannelAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            // El coordinador para el reproductor en línea antes de
            // arrancar este; el manejador del evento aplica la fuente.
            _playbackCoordinator.Play(PlaybackTarget.Fullscreen, channel);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The channel could not be played.";
            LogPlayChannelFailed(ex);
        }

        return Task.CompletedTask;
    }

    // Pausa del ciclo de vida (PlayerPage.OnDisappearing): el canal se
    // conserva para reanudarlo al volver al reproductor.
    public void PauseFullscreen() => _playbackCoordinator.Pause(PlaybackTarget.Fullscreen);

    // Reanudación del ciclo de vida (PlayerPage.OnAppearing): devuelve true
    // cuando hay un canal que reanudar, para que la página llame a Play()
    // sobre el MediaElement.
    public bool ResumeFullscreen()
    {
        if (_playbackCoordinator.CurrentChannel is null)
        {
            return false;
        }

        if (_playbackCoordinator.IsPlaying && _playbackCoordinator.ActiveTarget == PlaybackTarget.Fullscreen)
        {
            return false;
        }

        _playbackCoordinator.ResumePlayback(PlaybackTarget.Fullscreen);
        return true;
    }

    // Aplica el estado del coordinador a este reproductor: si otro
    // reproductor ha tomado el relevo (o se ha hecho stop), la fuente se
    // vacía y el MediaElement se para; si este es el activo y está
    // sonando, se asegura la fuente del canal actual. En pausa se
    // conserva la fuente para reanudar desde la posición.
    private void OnPlaybackChanged(object? sender, EventArgs e)
    {
        if (_playbackCoordinator.ActiveTarget != PlaybackTarget.Fullscreen)
        {
            CurrentSource = null;
            return;
        }

        if (!_playbackCoordinator.IsPlaying)
        {
            return;
        }

        ChannelItemViewModel? channel = _playbackCoordinator.CurrentChannel;
        if (channel is null)
        {
            return;
        }

        try
        {
            if (CurrentChannel != channel || CurrentSource is null)
            {
                CurrentChannel = channel;
                CurrentSource = MediaSource.FromUri(channel.Channel.StreamUrl);
                NowPlaying = channel.Title;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = "The channel could not be played.";
            LogPlayChannelFailed(ex);
        }
    }

    partial void OnErrorMessageChanged(string? value) => HasError = !string.IsNullOrWhiteSpace(value);

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to play the selected channel.")]
    private partial void LogPlayChannelFailed(Exception exception);
}
