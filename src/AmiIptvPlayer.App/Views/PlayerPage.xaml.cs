using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views.Controls;
using AmiIptvPlayer.Domain.Models;
using Microsoft.Extensions.Logging;

#if ANDROID
using AmiIptvPlayer.App.Platforms.Android;
#endif

namespace AmiIptvPlayer.App.Views;

// Reproductor a pantalla completa con OSD propio (pauta 51): sin
// controles de serie de ExoPlayer. Tocar el vídeo enseña el OSD
// con su flechita en el borde izquierdo; la flechita abre el
// panel lateral deslizándose hacia la derecha para cambiar de
// canal/película/episodio sin salir. El botón de pantalla
// completa del OSD sale a la vista de origen: si venía de Inicio
// en línea, sin parar (sigue en línea sonando o en pausa); desde
// otra vista, como el atrás (para y conserva el canal, que en
// Inicio se verá en pausa). El stop del OSD limpia la selección
// y sale. El atrás cierra primero el panel si está abierto.
public sealed partial class PlayerPage : ContentPage, IQueryAttributable
{
    // Ancho del panel lateral: cerrado, el conjunto se desplaza
    // esto a la izquierda y solo queda la flechita en el borde.
    private const double SidebarWidth = 320;

    private readonly PlayerViewModel _viewModel;
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly PlayerSidebarViewModel _sidebarViewModel;
    private readonly ILogger<PlayerPage> _logger;
    private readonly VideoTapHandler _videoTapHandler;
    private string? _originRoute;
    private string? _originPageName;
    private bool _exiting;

    // Salida a Inicio sin parar: OnDisappearing no debe hacer el
    // StopAll de siempre, que pararía lo traspasado a en línea.
    private bool _transferringToInline;

    // Siguiente episodio ya resuelto para el que suena (botón
    // «Siguiente capítulo» de los últimos 10 s).
    private int _nextEpisodeResolvedForEntry = -1;

    // Suscrita a los eventos de los ViewModels singleton: la
    // página es transitoria, así que se suscribe al aparecer y
    // se desuscribe al desaparecer, o cada visita dejaría una
    // página muerta escuchando (y actuando) para siempre.
    private bool _subscribedToViewModels;

    public PlayerPage(
        PlayerViewModel viewModel,
        ChannelsViewModel channelsViewModel,
        PlayerSidebarViewModel sidebarViewModel,
        ILogger<PlayerPage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(sidebarViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _channelsViewModel = channelsViewModel;
        _sidebarViewModel = sidebarViewModel;
        _logger = logger;
        // Toque simple: enseña/oculta el OSD (o cierra el
        // panel). Doble toque: avance/retroceso según el lado
        // (decisión de David del 2027-01-01).
        _videoTapHandler = new VideoTapHandler(
            OnVideoSingleTapped,
            isRightSide => _viewModel.DoubleTapSeekAsync(isRightSide),
            logger);
        BindingContext = viewModel;
        SidebarView.BindingContext = sidebarViewModel;
        SidebarContainer.TranslationX = -SidebarWidth;
        // Sin estas suscripciones el fallo de ExoPlayer nunca llegaba a
        // la UI y el reproductor se quedaba en negro sin decir nada
        // (pauta 26: canales M+ con códec sin decodificador).
        PlayerElement.MediaFailed += OnMediaFailed;
        PlayerElement.MediaOpened += OnMediaOpened;
        // Pauta 55: el playWhenReady nativo se sincroniza con el
        // coordinador para que nunca discrepen.
        PlayerElement.PlayWhenReadyChanged += OnPlayWhenReadyChanged;
        // OSD propio (pauta 51): posición, pistas y fin del VOD.
        PlayerElement.PositionChanged += OnPositionChanged;
        PlayerElement.TracksChanged += OnTracksChanged;
        PlayerElement.PlaybackEnded += OnPlaybackEnded;
        // Los eventos de los ViewModels singleton (OSD, stop,
        // cierre del panel) se suscriben en OnAppearing y se
        // desuscriben en OnDisappearing: esta página es
        // transitoria y en el constructor fugaría una instancia
        // por visita. Los del propio ExoPlayerView se quedan aquí.
    }

    private void SubscribeToViewModels()
    {
        if (_subscribedToViewModels)
        {
            return;
        }

        _subscribedToViewModels = true;
        _viewModel.Osd.SeekRequested += OnSeekRequested;
        _viewModel.Osd.FullscreenRequested += OnFullscreenRequested;
        _viewModel.Osd.NextEpisodeRequested += OnNextEpisodeRequested;
        _viewModel.Osd.AudioTrackSelected += OnAudioTrackSelected;
        _viewModel.Osd.SubtitleTrackSelected += OnSubtitleTrackSelected;
        _viewModel.StopSelectionRequested += OnStopSelectionRequested;
        _sidebarViewModel.CloseRequested += OnSidebarCloseRequested;
    }

    private void UnsubscribeFromViewModels()
    {
        if (!_subscribedToViewModels)
        {
            return;
        }

        _subscribedToViewModels = false;
        _viewModel.Osd.SeekRequested -= OnSeekRequested;
        _viewModel.Osd.FullscreenRequested -= OnFullscreenRequested;
        _viewModel.Osd.NextEpisodeRequested -= OnNextEpisodeRequested;
        _viewModel.Osd.AudioTrackSelected -= OnAudioTrackSelected;
        _viewModel.Osd.SubtitleTrackSelected -= OnSubtitleTrackSelected;
        _viewModel.StopSelectionRequested -= OnStopSelectionRequested;
        _sidebarViewModel.CloseRequested -= OnSidebarCloseRequested;
    }

    // Tocar una fila del panel reprodujo algo: el panel se
    // desliza fuera, la flechita vuelve y el OSD recupera su
    // auto-hide.
    private void OnSidebarCloseRequested(object? sender, EventArgs e) =>
        _ = SafeFireAndForget.RunAsync(SetSidebarOpenAsync(false), _logger);

    private void OnMediaFailed(object? sender, ExoPlayerMediaFailedEventArgs e) =>
        _viewModel.ReportPlaybackFailure(e.ErrorMessage);

    private void OnMediaOpened(object? sender, EventArgs e) => _viewModel.ReportPlaybackOpened();

    private void OnPlayWhenReadyChanged(object? sender, ExoPlayerPlayWhenReadyChangedEventArgs e) =>
        _viewModel.ReportFullscreenNativePlaybackState(e.PlayWhenReady);

    private void OnPositionChanged(object? sender, ExoPlayerPositionChangedEventArgs e)
    {
        _viewModel.ReportFullscreenPosition(e.Position, e.Duration);
        if (_viewModel.CurrentChannel is { Channel.Kind: ContentKind.Episode } current)
        {
            if (_nextEpisodeResolvedForEntry != current.Channel.Number)
            {
                _nextEpisodeResolvedForEntry = current.Channel.Number;
                _ = SafeFireAndForget.RunAsync(ResolveNextEpisodeAsync(current), _logger);
            }
        }
        else
        {
            // Ya no suena un episodio (película, directo o nada):
            // el «Siguiente capítulo» del anterior no se queda
            // sobre este contenido.
            _nextEpisodeResolvedForEntry = -1;
            _viewModel.Osd.SetHasNextEpisode(false);
        }
    }

    private async Task ResolveNextEpisodeAsync(ChannelItemViewModel current)
    {
        ChannelItemViewModel? next = await _channelsViewModel.ResolveNextEpisodeItemAsync(
            current,
            CancellationToken.None);
        if (_nextEpisodeResolvedForEntry == current.Channel.Number
            && _viewModel.IsCurrentFullscreen(current))
        {
            _viewModel.Osd.SetHasNextEpisode(next is not null);
        }
    }

    private void OnTracksChanged(object? sender, ExoPlayerTracksChangedEventArgs e) =>
        _viewModel.ReportFullscreenTracks(e.AudioTracks, e.SubtitleTracks);

    // El VOD terminó: siguiente capítulo automático si es un
    // episodio y el ajuste está activado; película terminada o
    // último episodio sin siguiente es como darle al stop: se
    // deselecciona y se sale a la vista de origen (decisión de
    // David en la revisión de la PR #7); episodio con siguiente
    // y automático desactivado se queda en pausa al final con
    // el OSD visible.
    private void OnPlaybackEnded(object? sender, EventArgs e) =>
        _ = SafeFireAndForget.RunAsync(HandlePlaybackEndedAsync(), _logger);

    private async Task HandlePlaybackEndedAsync()
    {
        if (_viewModel.CurrentChannel is not { } current)
        {
            return;
        }

        PlaybackEndedOutcome outcome = await _channelsViewModel.HandlePlaybackEndedAsync(
            current,
            PlaybackTarget.Fullscreen);
        if (outcome is PlaybackEndedOutcome.StoppedAndCleared)
        {
            await StopAndExitAsync();
        }
        else if (outcome is PlaybackEndedOutcome.PausedAtEnd
            && _viewModel.IsCurrentFullscreen(current))
        {
            _viewModel.Osd.Show();
        }
    }

    private void OnSeekRequested(object? sender, TimeSpan position) =>
        PlayerElement.SeekTo(position);

    private void OnAudioTrackSelected(object? sender, PlayerTrackOption track) =>
        PlayerElement.SelectAudioTrack(track.Id);

    private void OnSubtitleTrackSelected(object? sender, PlayerTrackOption track) =>
        PlayerElement.SelectSubtitleTrack(track.Id);

    private void OnNextEpisodeRequested(object? sender, EventArgs e) =>
        _ = SafeFireAndForget.RunAsync(PlayNextEpisodeAsync(), _logger);

    private async Task PlayNextEpisodeAsync()
    {
        if (_viewModel.CurrentChannel is { } current)
        {
            await _channelsViewModel.TryPlayNextEpisodeAsync(
                current,
                PlaybackTarget.Fullscreen,
                onlyIfAutoPlayEnabled: false);
        }
    }

    // Tocar cualquier parte del vídeo enseña el OSD (con su
    // flechita lateral) o lo oculta; con el panel abierto, el
    // toque lo cierra. El doble toque avanza/retrocede según
    // el lado y no toca la visibilidad del OSD.
    private void OnVideoTapped(object? sender, TappedEventArgs e)
    {
        if (sender is View video && e.GetPosition(video) is { } point && video.Width > 0)
        {
            _videoTapHandler.OnTap(point.X >= video.Width / 2);
        }
        else
        {
            OnVideoSingleTapped();
        }
    }

    private void OnVideoSingleTapped()
    {
        if (_sidebarViewModel.IsOpen)
        {
            _ = SafeFireAndForget.RunAsync(SetSidebarOpenAsync(false), _logger);
            return;
        }

        _viewModel.Osd.ToggleVisible();
    }

    // Flechita del borde izquierdo: abre/cierra el panel lateral
    // deslizándolo hacia la derecha/izquierda con transición.
    private void OnSidebarHandleClicked(object? sender, EventArgs e) =>
        _ = SafeFireAndForget.RunAsync(
            SetSidebarOpenAsync(!_sidebarViewModel.IsOpen),
            _logger);

    private async Task SetSidebarOpenAsync(bool open)
    {
        if (open)
        {
            if (_viewModel.CurrentChannel is not { } current)
            {
                return;
            }

            _viewModel.Osd.SuppressAutoHide = true;
            _viewModel.Osd.Show();
            SidebarHandle.Text = "❮";
            Task slide = SidebarContainer.TranslateToAsync(
                0,
                0,
                250,
                Easing.CubicOut);
            await _sidebarViewModel.OpenForAsync(current, CancellationToken.None);
            SidebarView.ScrollToCurrent();
            await slide;
            // Otra vez con el panel ya en su sitio y la lista
            // medida: el primer posicionado puede caer antes de
            // que la CollectionView tenga tamaño.
            SidebarView.ScrollToCurrent();
        }
        else
        {
            _sidebarViewModel.Close();
            SidebarHandle.Text = "❯";
            await SidebarContainer.TranslateToAsync(
                -SidebarWidth,
                0,
                250,
                Easing.CubicOut);
            _viewModel.Osd.SuppressAutoHide = false;
        }
    }

    // Botón de pantalla completa del OSD: sale a la vista de
    // origen. Si venía de Inicio en línea, sin parar: sigue en
    // línea sonando o en pausa por donde iba. Desde otra vista
    // (Canales, Guía, ficha) sale como el atrás: para y conserva
    // el canal, que en Inicio se verá en pausa.
    private void OnFullscreenRequested(object? sender, EventArgs e)
    {
        if (_originPageName == "HomePage")
        {
            _ = SafeFireAndForget.RunAsync(ExitToInlineAsync(), _logger);
        }
        else
        {
            _ = SafeFireAndForget.RunAsync(ExitPlayerAsync(), _logger);
        }
    }

    // Stop del OSD: ningún canal seleccionado y salida a la vista
    // de origen.
    private void OnStopSelectionRequested(object? sender, EventArgs e) =>
        _ = SafeFireAndForget.RunAsync(StopAndExitAsync(), _logger);

    private async Task StopAndExitAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        FlushPosition();
        PlayerElement.Stop();
        _viewModel.StopAndClearSelection();
        RestoreChromeAndOrientation();
        await NavigateToOriginAsync();
    }

    private async Task ExitToInlineAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _transferringToInline = true;
        FlushPosition();
        _viewModel.ExitToInline();
        RestoreChromeAndOrientation();
        await NavigateToOriginAsync();
    }

    // Página de origen explícita en la ruta (?origin=HomePage): la
    // pila de Shell no siempre incluye la raíz de la sección y
    // deducirla de la penúltima página mandaba atrás a Canales
    // aunque se hubiera abierto desde Inicio.
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("origin", out object? origin)
            && origin is string originPage
            && PlayerViewModel.RouteForOriginPage(originPage) is { } route)
        {
            _originRoute = route;
            _originPageName = originPage;
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        SubscribeToViewModels();
        // Cada aparición es una salida nueva: si esta instancia
        // quedó en la pila tras salir y reaparece, el atrás no debe
        // tragarse por el _exiting de la salida anterior.
        _exiting = false;
        _transferringToInline = false;
        // El siguiente capítulo se vuelve a resolver en esta
        // aparición: al salir, el OSD lo limpió, y sin resetear
        // la marca el botón no volvería para el mismo episodio.
        _nextEpisodeResolvedForEntry = -1;
        _viewModel.Osd.SetHasNextEpisode(false);
        PlayerElement.IsPlaybackActive = true;
        // La sección desde la que se abrió el reproductor (la página
        // debajo de esta en la pila de navegación): la salida navega a
        // su ruta absoluta. Solo se guarda la primera vez.
        _originRoute ??= OriginRouteFromStack();
        // Pantalla completa de verdad: sin barra de navegación de la app
        // ni menú lateral, y en Android sin barras del sistema.
        Shell.SetNavBarIsVisible(this, false);
        Shell.SetFlyoutBehavior(this, FlyoutBehavior.Disabled);
#if ANDROID
        if (Platform.CurrentActivity is MainActivity activity)
        {
            activity.SetPlayerFullscreen(true);
        }
#endif
        // Idiomas preferidos de Ajustes, por si cambiaron desde la
        // última reproducción.
        _ = SafeFireAndForget.RunAsync(
            _viewModel.LoadPlaybackSettingsAsync(),
            _logger);
        // Igual que en Inicio (pauta 55): si el coordinador ya decía
        // que sonaba pero el nativo estaba parado, Play() lo reafirma.
        if (_viewModel.ResumeFullscreen() || _viewModel.FullscreenIsPlaying)
        {
            PlayerElement.Play();
        }

        _viewModel.Osd.Show();
    }

    // Botón atrás de Android y gesto atrás: con el panel lateral
    // abierto lo cierran; si no, cierran el reproductor y vuelven
    // a la sección desde la que se abrió. Volviendo a Inicio,
    // igual que con el botón de pantalla completa: sin parar, lo
    // que sonaba sigue sonando en línea y lo pausado sigue en
    // pausa.
    protected override bool OnBackButtonPressed()
    {
        if (_sidebarViewModel.IsOpen)
        {
            _ = SafeFireAndForget.RunAsync(SetSidebarOpenAsync(false), _logger);
            return true;
        }

        _ = SafeFireAndForget.RunAsync(
            _originPageName == "HomePage" ? ExitToInlineAsync() : ExitPlayerAsync(),
            _logger);
        return true;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        UnsubscribeFromViewModels();
        FlushPosition();
        PlayerElement.IsPlaybackActive = false;
        _sidebarViewModel.Close();
        SidebarContainer.TranslationX = -SidebarWidth;
        SidebarHandle.Text = "❯";
        _viewModel.Osd.SuppressAutoHide = false;
        if (!_transferringToInline)
        {
            // Al salir del reproductor se para de verdad (pauta
            // 45): Stop del elemento nativo y StopAll del
            // coordinador, que además vacía la fuente del
            // ViewModel. El canal se conserva para verlo en pausa
            // al volver a Inicio (pauta 51) y el error se limpia
            // (pauta 37). Si la salida es a Inicio sin parar, lo
            // traspasado a en línea no se toca.
            PlayerElement.Stop();
            _viewModel.StopFullscreen();
        }

        RestoreChromeAndOrientation();
    }

    // Guarda la posición inmediata antes de salir/traspasar, sin
    // esperar al siguiente sondeo del OSD.
    private void FlushPosition()
    {
        (TimeSpan position, TimeSpan duration) = PlayerElement.GetPosition();
        if (duration > TimeSpan.Zero)
        {
            _viewModel.ReportFullscreenPosition(position, duration);
        }
    }

    // Restaura barra de navegación, menú lateral y orientación
    // normal. Idempotente: lo llaman la salida explícita (antes de
    // navegar, pauta 76) y OnDisappearing, llegue o no a dispararse
    // al cambiar de sección.
    private void RestoreChromeAndOrientation()
    {
        Shell.SetNavBarIsVisible(this, true);
        // Quita el override local: vuelve el Flyout del Shell.
        ClearValue(Shell.FlyoutBehaviorProperty);
#if ANDROID
        if (Platform.CurrentActivity is MainActivity activity)
        {
            activity.SetPlayerFullscreen(false);
        }
#endif
    }

    // Salida del reproductor (pautas 27 y 76): primero se para la
    // reproducción y se restaura la orientación normal aquí mismo,
    // sin depender de que OnDisappearing se dispare al navegar, y
    // después se navega a donde estaba el usuario: Pop a la ficha
    // si se abrió desde una, ruta absoluta de la sección en caso
    // contrario (Canales por defecto). El canal se conserva en el
    // coordinador para verlo en pausa en Inicio (pauta 51), pero
    // esta página ya no reanuda sola si vuelve a aparecer
    // (ExitFullscreen).
    private async Task ExitPlayerAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        FlushPosition();
        PlayerElement.Stop();
        _viewModel.ExitFullscreen();
        RestoreChromeAndOrientation();
        await NavigateToOriginAsync();
    }

    private async Task NavigateToOriginAsync()
    {
        Shell? shell = Shell.Current;
        if (shell is null)
        {
            _exiting = false;
            _transferringToInline = false;
            return;
        }

        try
        {
            await shell.GoToAsync(PlayerViewModel.ResolveExitRoute(_originRoute));
        }
        catch (Exception ex)
        {
            LogExitPlayerFailed(ex);
            _exiting = false;
            _transferringToInline = false;
        }
    }

    // Ruta Shell de la página debajo del reproductor en la pila, o null
    // si la pila no se puede recuperar (la salida usa //ChannelsPage).
    // La lectura es defensiva y nunca lanza (pauta 54): durante el push
    // inicial de la página, Shell.Current.Navigation puede ser null y
    // leer NavigationStack reventaba con NullReferenceException en
    // OnAppearing, así que el primer play a pantalla completa fallaba
    // siempre y solo el segundo (reanudar) funcionaba.
    private string? OriginRouteFromStack()
    {
        try
        {
            IReadOnlyList<Page>? stack = Shell.Current?.Navigation?.NavigationStack;
            return PlayerViewModel.OriginRouteFromPageTypeNames(
                stack?
                    .Select(static page => page?.GetType().Name)
                    .ToList());
        }
        catch (Exception ex)
        {
            LogOriginRouteFailed(ex);
            return null;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to exit the fullscreen player.")]
    private partial void LogExitPlayerFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Could not read the origin route from the navigation stack; the player will exit to Channels.")]
    private partial void LogOriginRouteFailed(Exception exception);
}
