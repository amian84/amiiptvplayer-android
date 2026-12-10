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

    // Carga del stream en curso: se activa al asignar una fuente nueva y
    // se apaga cuando el MediaElement abre el stream (MediaOpened) o
    // falla (MediaFailed). Sin él, abrir el reproductor dejaba la UI
    // quieta mientras ExoPlayer almacenaba en búfer (pauta 31).
    [ObservableProperty]
    private bool _isBusy;

    // Rutas Shell de las secciones de origen, por nombre de página y
    // nunca por tipo: los ViewModels se compilan enlazados en el
    // proyecto de tests, sin el ensamblado de las vistas (igual que
    // SeriesDetailRoute en ChannelsViewModel).
    public static string? RouteForOriginPage(string pageTypeName) => pageTypeName switch
    {
        "HomePage" => "//HomePage",
        "ChannelsPage" => "//ChannelsPage",
        "FavouritesPage" => "//FavouritesPage",
        "MoviesPage" => "//MoviesPage",
        "SeriesPage" => "//SeriesPage",
        "GuidePage" => "//GuidePage",
        "SettingsPage" => "//SettingsPage",
        _ => null,
    };

    // Ruta de salida del reproductor: siempre la ruta absoluta de la
    // sección de origen (Canales por defecto). No se usa GoToAsync(".."):
    // el Pop solo saca una página, así que con dos PlayerPage apiladas
    // (o cualquier página intermedia) el usuario seguiría dentro de un
    // reproductor; la navegación absoluta aterriza seguro en la sección
    // de origen y cierra el reproductor (pauta 27).
    public static string ResolveExitRoute(string? originRoute) =>
        string.IsNullOrWhiteSpace(originRoute) ? "//ChannelsPage" : originRoute;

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
            IsBusy = false;
            ErrorMessage = "The channel could not be played.";
            LogPlayChannelFailed(ex);
        }

        return Task.CompletedTask;
    }

    // Fallo de reproducción del MediaElement (MediaFailed): ExoPlayer no
    // pudo cargar o decodificar el stream. Sin este puente el reproductor
    // se quedaba en negro sin decir nada: el fallo nunca llegaba a la UI.
    // Es el caso de los canales M+ cuando el dispositivo no tiene
    // decodificador para su códec (pauta 26): la app no puede saber el
    // códec desde aquí, pero el usuario ve por fin por qué no suena. El
    // detalle técnico queda en los logs, no en la UI.
    public void ReportPlaybackFailure(string? errorDetail)
    {
        IsBusy = false;
        ErrorMessage = "No se pudo reproducir este canal. El dispositivo no puede decodificar el stream o la señal no está disponible.";
        LogPlaybackFailed(errorDetail ?? "Unknown playback failure.");
    }

    // El MediaElement ha cargado el stream (MediaOpened): se acabó la
    // espera y se limpia cualquier error anterior.
    public void ReportPlaybackOpened()
    {
        IsBusy = false;
        ErrorMessage = null;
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
            IsBusy = false;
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
                ErrorMessage = null;
                IsBusy = true;
            }
        }
        catch (Exception ex)
        {
            IsBusy = false;
            ErrorMessage = "The channel could not be played.";
            LogPlayChannelFailed(ex);
        }
    }

    partial void OnErrorMessageChanged(string? value) => HasError = !string.IsNullOrWhiteSpace(value);

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to play the selected channel.")]
    private partial void LogPlayChannelFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Playback failed: {Reason}")]
    private partial void LogPlaybackFailed(string reason);
}
