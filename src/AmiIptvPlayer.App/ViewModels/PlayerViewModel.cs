using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// Reproductor a pantalla completa: reproduce un único canal, sin lista de
// canales (esa vista no existe: al tocar un canal se abre directamente aquí).
// La reproducción se coordina con el reproductor en línea de Inicio a través
// de IPlaybackCoordinator: solo uno de los dos suena a la vez.
public sealed partial class PlayerViewModel : ObservableObject
{
    // Mensaje único de error de reproducción (pauta 37): en español, el
    // mismo en el reproductor a pantalla completa, en línea (Inicio) y
    // en la Guía, para que el usuario no vea nunca el texto en inglés
    // «The channel could not be played.». El detalle técnico queda en
    // los logs, no en la UI.
    public const string PlaybackErrorMessage = "No se pudo reproducir este canal. El dispositivo no puede decodificar el stream o la señal no está disponible.";

    // Tiempo que el mensaje de error permanece en pantalla antes de
    // limpiarse solo (pauta 37): un fallo transitorio no debe quedarse
    // fijo para siempre. Con TimeProvider inyectado el temporizador es
    // testeable sin esperar en tiempo real.
    private static readonly TimeSpan ErrorDisplayDuration = TimeSpan.FromSeconds(8);

    private readonly IPlaybackCoordinator _playbackCoordinator;
    private readonly ILogger<PlayerViewModel> _logger;
    private readonly ILogService _logService;
    private readonly INotificationService _notificationService;
    private readonly IAppSettingsStore? _appSettingsStore;
    private readonly IPlayerSettingsStore? _playerSettingsStore;
    private readonly TimeProvider _timeProvider;

    // Temporizador del borrado automático del error y secuencia del
    // error que lo armó: si llega otro error mientras tanto, el
    // temporizador viejo no debe borrar el nuevo. El callback corre en
    // un hilo del pool y SetError/ClearError en el de UI, así que los
    // tres comparten lock: sin él, un error nuevo podía entrar entre la
    // comprobación de secuencia del callback viejo y su borrado, y el
    // callback disponía el temporizador nuevo y limpiaba el error nuevo.
    private readonly object _errorTimerLock = new();
    private ITimer? _errorTimer;
    private int _errorSequence;

    // Salida explícita del reproductor (pauta 76): tras darle atrás
    // la página no debe reanudar sola si vuelve a aparecer (p. ej. al
    // entrar en Cine quedaba un reproductor parado en negro que se
    // reabría). Solo un play nuevo levanta la supresión.
    private bool _resumeSuppressed;

    // Entrada a pantalla completa en pausa desde Inicio (pauta
    // 51: rotar a horizontal o botón del OSD con algo en pausa):
    // OnAppearing no debe autorreproducir lo que estaba en pausa.
    private bool _enteredPaused;

    // Guarda de reentrada del camino único a pantalla completa: las
    // guardas por entrada no impiden que dos entradas distintas (p.
    // ej. Guía y Canales vía menú) naveguen a la vez y apilen dos
    // PlayerPage, ni que el fallo de la primera pare lo que la
    // segunda ya está reproduciendo.
    private bool _navigatingToPlayer;

    public PlayerViewModel(IPlaybackCoordinator playbackCoordinator, ILogger<PlayerViewModel> logger, TimeProvider? timeProvider = null, ILogService? logService = null, INotificationService? notificationService = null, IAppSettingsStore? appSettingsStore = null, IPlayerSettingsStore? playerSettingsStore = null)
    {
        ArgumentNullException.ThrowIfNull(playbackCoordinator);
        ArgumentNullException.ThrowIfNull(logger);
        _playbackCoordinator = playbackCoordinator;
        _logger = logger;
        _logService = logService ?? NullLogService.Instance;
        _notificationService = notificationService ?? NullNotificationService.Instance;
        _appSettingsStore = appSettingsStore;
        _playerSettingsStore = playerSettingsStore;
        _timeProvider = timeProvider ?? TimeProvider.System;
        Osd = new PlayerOsdViewModel(_timeProvider);
        Osd.PlayPauseRequested += (_, _) => ToggleFullscreenPlayPause();
        Osd.StopRequested += (_, _) => StopSelectionRequested?.Invoke(this, EventArgs.Empty);
        _playbackCoordinator.PlaybackChanged += OnPlaybackChanged;
    }

    // OSD propio de pantalla completa (pauta 51): play/pausa y
    // stop los actúa este ViewModel; seek, pantalla completa,
    // siguiente capítulo y pistas los actúa la página, que tiene
    // el reproductor nativo y la navegación.
    public PlayerOsdViewModel Osd { get; }

    // Stop del OSD: la página para, limpia la selección y sale a
    // la vista de origen (sin canal no hay nada que enseñar).
    public event EventHandler? StopSelectionRequested;

    // Idiomas preferidos de Ajustes (pauta 51), ligados al
    // reproductor para aplicarlos al reproducir: audio español y
    // subtítulos desactivados por defecto.
    [ObservableProperty]
    private string _preferredAudioLanguage = IAppSettingsStore.DefaultPreferredAudioLanguage;

    [ObservableProperty]
    private string _preferredSubtitleLanguage = IAppSettingsStore.DefaultPreferredSubtitleLanguage;

    // Posición a retomar a pantalla completa (pauta 51): solo VOD.
    public TimeSpan? FullscreenResumePosition =>
        CurrentChannel is { Channel.Kind: not ContentKind.Live }
            ? _playbackCoordinator.SavedPosition
            : null;

    // Relee los idiomas preferidos de Ajustes (al abrir el
    // reproductor): un cambio en Ajustes se aplica en la
    // siguiente reproducción sin reiniciar la app.
    public async Task LoadPlaybackSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (_appSettingsStore is null)
        {
            return;
        }

        PreferredAudioLanguage = TrackLanguages.NormalizeAudioCode(
            await _appSettingsStore.GetPreferredAudioLanguageAsync(cancellationToken));
        PreferredSubtitleLanguage = TrackLanguages.NormalizeSubtitleCode(
            await _appSettingsStore.GetPreferredSubtitleLanguageAsync(cancellationToken));
    }

    // Doble toque en el vídeo a pantalla completa (decisión de David del
    // 2027-01-01): lado derecho avanza y lado izquierdo
    // retrocede el intervalo de Ajustes (10 s por defecto).
    // El intervalo se lee en cada doble toque para que un
    // cambio en Ajustes valga sin reiniciar.
    public async Task DoubleTapSeekAsync(bool forward, CancellationToken cancellationToken = default)
    {
        int seconds = _playerSettingsStore is null
            ? IPlayerSettingsStore.DefaultSeekIntervalSeconds
            : await _playerSettingsStore.GetSeekIntervalSecondsAsync(cancellationToken);
        Osd.SeekBy(TimeSpan.FromSeconds(forward ? seconds : -seconds));
    }

    // Play/pausa del OSD a pantalla completa (pauta 51): pausa
    // mantiene lo seleccionado en pausa por donde iba.
    public void ToggleFullscreenPlayPause()
    {
        if (_playbackCoordinator.CurrentChannel is null)
        {
            return;
        }

        if (_playbackCoordinator.IsPlaying
            && _playbackCoordinator.ActiveTarget == PlaybackTarget.Fullscreen)
        {
            _playbackCoordinator.Pause(PlaybackTarget.Fullscreen);
        }
        else
        {
            _resumeSuppressed = false;
            _enteredPaused = false;
            _playbackCoordinator.ResumePlayback(PlaybackTarget.Fullscreen);
        }
    }

    // Posición del reproductor nativo: OSD y posición guardada
    // para retomar al salir a Inicio o volver. Solo se guarda la
    // de un VOD con posición o duración: la de un directo o un 0
    // sin duración (antes de abrir el stream) pisaba la posición
    // válida que había que retomar.
    public void ReportFullscreenPosition(TimeSpan position, TimeSpan duration)
    {
        Osd.UpdatePosition(position, duration);
        if (CurrentChannel is { Channel.Kind: not ContentKind.Live } channel
            && (position > TimeSpan.Zero || duration > TimeSpan.Zero))
        {
            _playbackCoordinator.ReportPosition(channel, position);
        }
    }

    // Lo que suena sigue siendo ese canal a pantalla completa:
    // para no actuar sobre un contenido nuevo cuando una
    // resolución asíncrona (siguiente capítulo) llega tarde.
    public bool IsCurrentFullscreen(ChannelItemViewModel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        return _playbackCoordinator.ActiveTarget == PlaybackTarget.Fullscreen
            && _playbackCoordinator.CurrentChannel?.Channel.Number
                == channel.Channel.Number;
    }

    public void ReportFullscreenTracks(
        IReadOnlyList<PlayerTrackOption> audioTracks,
        IReadOnlyList<PlayerTrackOption> subtitleTracks) =>
        Osd.SetTracks(audioTracks, subtitleTracks);

    [ObservableProperty]
    private ChannelItemViewModel? _currentChannel;

    [ObservableProperty]
    private string? _currentSource;

    [ObservableProperty]
    private string? _nowPlaying;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _hasError;

    // Carga del stream en curso: se activa al asignar una fuente nueva y
    // se apaga cuando el ExoPlayerView abre el stream (MediaOpened) o
    // falla (MediaFailed). Sin él, abrir el reproductor dejaba la UI
    // quieta mientras ExoPlayer almacenaba en búfer (pauta 31).
    [ObservableProperty]
    private bool _isBusy;

    // El reproductor a pantalla completa debe estar sonando según el
    // coordinador (pauta 55): se liga al IsPlaying del ExoPlayerView,
    // así una pausa del coordinador pausa el reproductor nativo de
    // verdad y una reanudación lo reproduce. False en pausa y cuando
    // el activo es el reproductor en línea de Inicio.
    [ObservableProperty]
    private bool _fullscreenIsPlaying;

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
        "NotificationsPage" => "//NotificationsPage",
        // Páginas empujadas sobre una sección (ficha de película o
        // episodio, «Ver todo», detalle de serie): la salida es un
        // Pop a donde estaba el usuario, no la ruta absoluta de una
        // sección. Pauta 76: sin esto, atrás desde una película iba
        // a Canales (la ruta por defecto) en vez de a su ficha, y la
        // pila de Cine conservaba el reproductor parado.
        "MovieDetailPage" => "..",
        "EpisodeDetailPage" => "..",
        "MoviesAllPage" => "..",
        "SeriesDetailPage" => "..",
        _ => null,
    };

    // Ruta de origen desde los nombres de tipo de las páginas de la pila
    // de navegación (la penúltima es la sección desde la que se abrió el
    // reproductor). Null si la pila no se puede leer, tiene menos de dos
    // páginas o la penúltima no es una sección conocida: la salida usa
    // //ChannelsPage (ResolveExitRoute). Recibe nombres y nunca tipos:
    // los ViewModels se compilan enlazados en el proyecto de tests, sin
    // el ensamblado de las vistas (pauta 54: OriginRouteFromStack
    // reventaba con NullReferenceException al calcular la ruta desde la
    // pila durante el push inicial de la página).
    public static string? OriginRouteFromPageTypeNames(IReadOnlyList<string?>? pageTypeNames)
    {
        if (pageTypeNames is not { Count: >= 2 })
        {
            return null;
        }

        string? origin = pageTypeNames[^2];
        return string.IsNullOrWhiteSpace(origin) ? null : RouteForOriginPage(origin);
    }

    // Ruta de salida del reproductor: la ruta absoluta de la sección
    // de origen (Canales por defecto), o ".." si se abrió desde una
    // ficha empujada sobre la sección (pauta 76: volver a donde
    // estaba). Desde una sección no se usa el Pop: con dos PlayerPage
    // apiladas el usuario seguiría dentro de un reproductor; la
    // navegación absoluta aterriza seguro en la sección de origen y
    // cierra el reproductor (pauta 27). Los guardas de reentrada de
    // cada entrada impiden apilar dos PlayerPage sobre una ficha.
    public static string ResolveExitRoute(string? originRoute) =>
        string.IsNullOrWhiteSpace(originRoute) ? "//ChannelsPage" : originRoute;

    // Ruta al reproductor con la página de origen explícita: la pila
    // de navegación de Shell no siempre incluye la página raíz de la
    // sección (desde Inicio la pila es solo [PlayerPage]), así que
    // deducir el origen de la penúltima página caía al defecto
    // //ChannelsPage y atrás desde pantalla completa abierta en
    // Inicio aterrizaba en Canales (arreglo de David del
    // 2026-12-15). Quien navega dice desde dónde; PlayerPage lo
    // recibe por query y la pila queda solo como respaldo.
    public static string PlayerRoute(string? originPageTypeName) =>
        !string.IsNullOrWhiteSpace(originPageTypeName)
        && RouteForOriginPage(originPageTypeName) is not null
            ? $"PlayerPage?origin={Uri.EscapeDataString(originPageTypeName)}"
            : "PlayerPage";

    public Task PlayChannelAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            _resumeSuppressed = false;
            _enteredPaused = false;
            // El coordinador para el reproductor en línea antes de
            // arrancar este; el manejador del evento aplica la fuente.
            _logService.LogInfo("Reproducción", $"Reproducir canal a pantalla completa: {channel.Title}.");
            _playbackCoordinator.Play(PlaybackTarget.Fullscreen, channel);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            IsBusy = false;
            SetError(PlaybackErrorMessage);
            LogPlayChannelFailed(ex);
            _logService.LogError("Reproducción", $"No se pudo reproducir el canal a pantalla completa: {channel.Title}.", ex);
        }

        return Task.CompletedTask;
    }

    // Reproduce a pantalla completa y navega a PlayerPage: es el
    // camino único de las cuatro entradas (Canales/Inicio, Guía y
    // fichas de película y episodio). Si la navegación falla después
    // de ordenar reproducir, se para la reproducción y el
    // coordinador queda en estado limpio, en vez de quedar
    // «sonando» a pantalla completa sin PlayerPage ni volver a
    // sonar en línea (decisión de David del 2026-12-16, OQ-3 de la
    // revisión de la PR #5). El fallo se relanza para que cada
    // entrada enseñe su error como hasta ahora.
    public async Task PlayChannelAndNavigateAsync(
        ChannelItemViewModel channel,
        Func<CancellationToken, Task> navigateAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(navigateAsync);
        if (_navigatingToPlayer)
        {
            return;
        }

        _navigatingToPlayer = true;
        try
        {
            await PlayChannelAsync(channel, cancellationToken);
            try
            {
                await navigateAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _ = ex; // La loguea y la enseña cada entrada.
                // Solo se para si lo que suena sigue siendo este canal
                // a pantalla completa: si mientras se navegaba el
                // usuario ya puso otra cosa (p. ej. un canal en
                // línea), esa reproducción válida no se toca. La
                // excepción la loguea y la enseña cada entrada; aquí
                // no se duplica en un sink que no redacta URLs.
                if (_playbackCoordinator.ActiveTarget == PlaybackTarget.Fullscreen
                    && _playbackCoordinator.CurrentChannel == channel)
                {
                    StopFullscreen();
                }

                throw;
            }
        }
        finally
        {
            _navigatingToPlayer = false;
        }
    }

    // Fallo de reproducción del ExoPlayerView (MediaFailed): ExoPlayer no
    // pudo cargar o decodificar el stream. Sin este puente el reproductor
    // se quedaba en negro sin decir nada: el fallo nunca llegaba a la UI.
    // Es el caso de los canales M+ cuando el dispositivo no tiene
    // decodificador para su códec (pauta 26): la app no puede saber el
    // códec desde aquí, pero el usuario ve por fin por qué no suena. El
    // detalle técnico queda en los logs, no en la UI.
    public void ReportPlaybackFailure(string? errorDetail)
    {
        IsBusy = false;
        SetError(PlaybackErrorMessage);
        // El error también queda en «Notificaciones» (pauta 73), con el
        // canal si se conoce y sin el detalle técnico ni la URL.
        string? title = CurrentChannel?.Title;
        _notificationService.Notify(
            NotificationLevel.Error,
            title is null
                ? "No se pudo reproducir el canal."
                : $"No se pudo reproducir el canal «{title}».");
        // A ILogger solo va el texto fijo: el detalle crudo puede traer
        // la URL del stream con credenciales y ese sink no redacta.
        LogPlaybackFailed();
        // El detalle técnico lo escribe el servicio de logs: las URLs
        // que pueda traer se redactan allí antes de escribir.
        _logService.LogError("Reproducción", $"Fallo de reproducción: {errorDetail ?? "sin detalle"}.");
    }

    // El ExoPlayerView ha cargado el stream (MediaOpened): se acabó la
    // espera y se limpia cualquier error anterior.
    public void ReportPlaybackOpened()
    {
        IsBusy = false;
        ClearError();
        _logService.LogInfo("Reproducción", $"Stream abierto: {CurrentChannel?.Title ?? "sin canal"}.");
    }

    // Limpieza explícita del error (pauta 37): al cambiar de vista
    // (PlayerPage.OnDisappearing) el mensaje no se queda pegado para la
    // próxima vez que se abra el reproductor.
    public void ClearError()
    {
        lock (_errorTimerLock)
        {
            // La secuencia también avanza al limpiar: un callback ya en
            // vuelo del temporizador dispuesto no debe limpiar un error
            // posterior.
            _errorSequence++;
            _errorTimer?.Dispose();
            _errorTimer = null;
            ErrorMessage = null;
        }
    }

    // Muestra el error y arma su borrado automático al cabo de
    // ErrorDisplayDuration. Un error nuevo rearma el temporizador: el
    // mensaje visible siempre tiene sus 8 segundos completos.
    private void SetError(string message)
    {
        lock (_errorTimerLock)
        {
            ErrorMessage = message;
            int sequence = ++_errorSequence;
            _errorTimer?.Dispose();
            _errorTimer = _timeProvider.CreateTimer(OnErrorExpired, sequence, ErrorDisplayDuration, Timeout.InfiniteTimeSpan);
        }
    }

    // El temporizador de borrado automático ha vencido: solo limpia el
    // error que lo armó; si mientras tanto llegó otro error, ese tiene
    // su propio temporizador. Corre en un hilo del pool: el binding de
    // MAUI lleva el cambio de propiedad al hilo de UI. La comprobación
    // y el borrado van bajo el mismo lock que SetError/ClearError.
    private void OnErrorExpired(object? state)
    {
        lock (_errorTimerLock)
        {
            if (state is int sequence && sequence == _errorSequence)
            {
                _errorTimer?.Dispose();
                _errorTimer = null;
                ErrorMessage = null;
            }
        }
    }

    // Los controles nativos del reproductor a pantalla completa han
    // cambiado su playWhenReady (pauta 55): se sincroniza el
    // coordinador, que no se enteraba de la pausa/play de los botones
    // del PlayerView y acababa desincronizado del ExoPlayer real.
    public void ReportFullscreenNativePlaybackState(bool playWhenReady) =>
        _playbackCoordinator.ReportNativePlaybackState(PlaybackTarget.Fullscreen, playWhenReady);

    // Parada del ciclo de vida (PlayerPage.OnDisappearing): para el
    // reproductor a pantalla completa y vacía su fuente (StopAll), para
    // que nada siga sonando al salir del reproductor (pauta 45). El
    // canal se conserva en el coordinador para reanudarlo al volver a
    // una vista con reproductor; la fuente se vuelve a asignar al
    // reanudar, así que la parada no rompe la reanudación. Se prefiere
    // a la pausa al salir de la página porque la pausa conserva la
    // fuente en el ViewModel y un cambio posterior de fuente podía
    // reactivar el reproductor de una página ya sacada de la pila. Si
    // el relevo ya lo tiene Inicio en línea, no se para lo de allí:
    // solo se limpia lo de pantalla completa.
    public void StopFullscreen()
    {
        if (_playbackCoordinator.ActiveTarget
            is PlaybackTarget.Fullscreen or PlaybackTarget.None)
        {
            _playbackCoordinator.StopAll();
        }
        else
        {
            // Otro reproductor tiene el relevo (Inicio en línea):
            // parar aquí no debe parar lo que suena allí. Solo se
            // limpia lo de pantalla completa.
            CurrentChannel = null;
            NowPlaying = null;
            OnPropertyChanged(nameof(FullscreenResumePosition));
            CurrentSource = null;
            FullscreenIsPlaying = false;
            IsBusy = false;
            Osd.SetSelection(null, isLive: true, isPlaying: false, entryNumber: null);
        }

        ClearError();
    }

    // Salida explícita del reproductor (atrás o botón de pantalla
    // completa, pauta 76): para la reproducción del reproductor único
    // y suprime la reanudación automática si la página vuelve a
    // aparecer sin un play nuevo, para que entrar en la sección no
    // reabra un reproductor parado en negro.
    public void ExitFullscreen()
    {
        _resumeSuppressed = true;
        StopFullscreen();
    }

    // Salida con el botón de pantalla completa del OSD viniendo de
    // Inicio en línea (pauta 51): se vuelve a Inicio sin parar, lo
    // que sonaba sigue sonando en línea y lo que estaba en pausa
    // sigue en pausa, por donde iba. Esta página ya no reanuda
    // sola si vuelve a aparecer.
    public void ExitToInline()
    {
        _resumeSuppressed = true;
        _playbackCoordinator.TransferTo(PlaybackTarget.Inline);
        ClearError();
    }

    // Stop del OSD a pantalla completa (pauta 51): ningún canal
    // seleccionado; la página sale después a la vista de origen.
    public void StopAndClearSelection()
    {
        _resumeSuppressed = true;
        _playbackCoordinator.StopAndClearSelection();
        ClearError();
    }

    // Reanudación del ciclo de vida (PlayerPage.OnAppearing): devuelve true
    // cuando hay un canal que reanudar, para que la página llame a Play()
    // sobre el ExoPlayerView.
    // La próxima aparición es en pausa (desde Inicio en pausa):
    // no autorreproducir al aparecer.
    public void PreparePausedEntry() => _enteredPaused = true;

    public bool ResumeFullscreen()
    {
        if (_resumeSuppressed || _enteredPaused || _playbackCoordinator.CurrentChannel is null)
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
    // vacía y el reproductor se para; si este es el activo y está
    // sonando, se asegura la fuente del canal actual. En pausa se
    // conserva la fuente para reanudar desde la posición. La fuente es
    // la URL del stream como string: asignarla nunca lanza, así que la
    // cadena síncrona PlaybackChanged no puede reventar con el
    // NullReferenceException del primer play a pantalla completa
    // (pauta 52, antes MediaSource.FromUri del toolkit).
    private void OnPlaybackChanged(object? sender, EventArgs e)
    {
        // El estado se aplica al reproductor nativo antes que la fuente
        // (pauta 55): al pausar o al tomar el relevo Inicio,
        // FullscreenIsPlaying=false pausa el ExoPlayer en el acto; al
        // reproducir, true lo arranca cuando la fuente se asigne.
        FullscreenIsPlaying = _playbackCoordinator.IsPlaying
            && _playbackCoordinator.ActiveTarget == PlaybackTarget.Fullscreen;

        ChannelItemViewModel? channel = _playbackCoordinator.CurrentChannel;
        if (channel is null)
        {
            // Stop del OSD: ningún canal seleccionado. La posición
            // a retomar se notifica antes de vaciar la fuente: el
            // binding carga la fuente sincrónicamente y su
            // manejador lee la posición ya notificada.
            CurrentChannel = null;
            NowPlaying = null;
            OnPropertyChanged(nameof(FullscreenResumePosition));
            CurrentSource = null;
            IsBusy = false;
            Osd.SetSelection(null, isLive: true, isPlaying: false, entryNumber: null);
            return;
        }

        if (_playbackCoordinator.ActiveTarget != PlaybackTarget.Fullscreen)
        {
            // Otro reproductor tiene el relevo (o parado por ciclo
            // de vida con el canal conservado): la fuente se vacía
            // para que nada suene aquí, y el canal queda para
            // reanudarlo.
            OnPropertyChanged(nameof(FullscreenResumePosition));
            CurrentSource = null;
            IsBusy = false;
            Osd.SetSelection(null, isLive: true, isPlaying: false, entryNumber: null);
            return;
        }

        if (CurrentChannel != channel || CurrentSource is null)
        {
            CurrentChannel = channel;
            // Antes de asignar la fuente, no después: al asignarla
            // el binding la carga sincrónicamente y lee la
            // posición a retomar, que debe ser ya la de este canal
            // y no la del anterior.
            OnPropertyChanged(nameof(FullscreenResumePosition));
            CurrentSource = channel.Channel.StreamUrl.AbsoluteUri;
            NowPlaying = channel.Title;
            ClearError();
            IsBusy = _playbackCoordinator.IsPlaying;
        }
        else
        {
            OnPropertyChanged(nameof(FullscreenResumePosition));
        }

        Osd.SetSelection(
            channel.Title,
            channel.Channel.Kind is ContentKind.Live,
            FullscreenIsPlaying,
            channel.Channel.Number);
    }

    partial void OnErrorMessageChanged(string? value) => HasError = !string.IsNullOrWhiteSpace(value);

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to play the selected channel.")]
    private partial void LogPlayChannelFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Playback failed.")]
    private partial void LogPlaybackFailed();

}
