using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views.Controls;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class HomePage : ContentPage
{
    private readonly ChannelsViewModel _viewModel;
    private readonly ILogger<HomePage> _logger;
    private readonly VideoTapHandler _videoTapHandler;
    private bool _landscape;

    // Inicio se ha visto en vertical en esta aparición: rotar a
    // horizontal solo pone pantalla completa si viene de vertical
    // en Inicio, no al volver de pantalla completa aún en
    // horizontal (pauta 51), que reabriría el reproductor en
    // bucle.
    private bool _seenPortraitWhileVisible;

    // Inicio está en pantalla: un cambio de tamaño con la página
    // oculta no pone pantalla completa ni marca el vertical.
    private bool _pageVisible;

    // Suscrita a los eventos del OSD del ViewModel singleton: la
    // página es transitoria, así que se suscribe al aparecer y
    // se desuscribe al desaparecer, o cada visita dejaría una
    // página muerta escuchando (y actuando) para siempre.
    private bool _subscribedToViewModel;

    public HomePage(ChannelsViewModel viewModel, ILogger<HomePage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        // Toque simple: enseña/oculta el OSD. Doble toque:
        // avance/retroceso según el lado (decisión de David
        // del 2027-01-01).
        _videoTapHandler = new VideoTapHandler(
            () => _viewModel.Osd.ToggleVisible(),
            isRightSide => _viewModel.DoubleTapSeekAsync(isRightSide),
            logger);
        BindingContext = viewModel;
        // El reproductor en línea aún no escuchaba MediaFailed (hueco
        // conocido, pauta 37): un fallo del stream en Inicio no llegaba
        // a la UI y el usuario no veía por qué no sonaba nada. Se
        // escucha por el mismo camino que el de pantalla completa: el
        // mismo mensaje en español y la misma limpieza al abrir bien.
        InlinePlayer.MediaFailed += OnInlineMediaFailed;
        InlinePlayer.MediaOpened += OnInlineMediaOpened;
        // Pauta 55: los botones play/pausa de los controles nativos
        // actúan sobre el ExoPlayer sin pasar por el coordinador; este
        // evento sincroniza el estado único con el reproductor real,
        // para que la pausa pare el audio y el play no duplique la
        // reproducción.
        InlinePlayer.PlayWhenReadyChanged += OnInlinePlayWhenReadyChanged;
        // OSD propio (pauta 51): posición, pistas, fin del VOD y
        // acciones que necesitan el reproductor o navegar.
        InlinePlayer.PositionChanged += OnInlinePositionChanged;
        InlinePlayer.TracksChanged += OnInlineTracksChanged;
        InlinePlayer.PlaybackEnded += OnInlinePlaybackEnded;
        // Los eventos del OSD (ViewModel singleton) se suscriben
        // en OnAppearing y se desuscriben en OnDisappearing: esta
        // página es transitoria y en el constructor fugaría una
        // instancia por visita. Los del propio ExoPlayerView se
        // quedan aquí.
    }

    private void SubscribeToViewModel()
    {
        if (_subscribedToViewModel)
        {
            return;
        }

        _subscribedToViewModel = true;
        _viewModel.Osd.SeekRequested += OnInlineSeekRequested;
        _viewModel.Osd.FullscreenRequested += OnInlineFullscreenRequested;
        _viewModel.Osd.AudioTrackSelected += OnInlineAudioTrackSelected;
        _viewModel.Osd.SubtitleTrackSelected += OnInlineSubtitleTrackSelected;
    }

    private void UnsubscribeFromViewModel()
    {
        if (!_subscribedToViewModel)
        {
            return;
        }

        _subscribedToViewModel = false;
        _viewModel.Osd.SeekRequested -= OnInlineSeekRequested;
        _viewModel.Osd.FullscreenRequested -= OnInlineFullscreenRequested;
        _viewModel.Osd.AudioTrackSelected -= OnInlineAudioTrackSelected;
        _viewModel.Osd.SubtitleTrackSelected -= OnInlineSubtitleTrackSelected;
    }

    private void OnInlineVideoTapped(object? sender, TappedEventArgs e)
    {
        if (sender is View video && e.GetPosition(video) is { } point && video.Width > 0)
        {
            _videoTapHandler.OnTap(point.X >= video.Width / 2);
        }
        else
        {
            _viewModel.Osd.ToggleVisible();
        }
    }

    private void OnInlinePositionChanged(object? sender, ExoPlayerPositionChangedEventArgs e) =>
        _viewModel.ReportInlinePosition(e.Position, e.Duration);

    private void OnInlineTracksChanged(object? sender, ExoPlayerTracksChangedEventArgs e) =>
        _viewModel.ReportInlineTracks(e.AudioTracks, e.SubtitleTracks);

    private void OnInlinePlaybackEnded(object? sender, EventArgs e) =>
        _ = SafeFireAndForget.RunAsync(_viewModel.HandleInlinePlaybackEndedAsync(), _logger);

    private void OnInlineSeekRequested(object? sender, TimeSpan position) =>
        InlinePlayer.SeekTo(position);

    private void OnInlineAudioTrackSelected(object? sender, PlayerTrackOption track) =>
        InlinePlayer.SelectAudioTrack(track.Id);

    private void OnInlineSubtitleTrackSelected(object? sender, PlayerTrackOption track) =>
        InlinePlayer.SelectSubtitleTrack(track.Id);

    // Botón de pantalla completa del OSD en línea: entra a
    // pantalla completa con lo seleccionado, sonando o en pausa
    // por donde iba.
    private void OnInlineFullscreenRequested(object? sender, EventArgs e) =>
        _ = SafeFireAndForget.RunAsync(
            _viewModel.EnterInlineFullscreenCommand.ExecuteAsync(null),
            _logger);

    // El stream en línea no se pudo cargar o decodificar: mismo mensaje
    // en español que en el reproductor a pantalla completa y el error
    // apuntado en «Notificaciones» (pauta 73). El detalle crudo del
    // evento no va a ILogger: puede traer la URL del stream con
    // credenciales y ese sink no redacta; solo se registra el fallo.
    private void OnInlineMediaFailed(object? sender, ExoPlayerMediaFailedEventArgs e)
    {
        _viewModel.ReportInlinePlaybackFailure();
        LogInlinePlaybackFailed();
    }

    // El stream en línea abrió bien: se limpia cualquier error anterior
    // para que no se quede fijo en pantalla (pauta 37).
    private void OnInlineMediaOpened(object? sender, EventArgs e) => _viewModel.ErrorMessage = null;

    private void OnInlinePlayWhenReadyChanged(object? sender, ExoPlayerPlayWhenReadyChangedEventArgs e) =>
        _viewModel.ReportInlineNativePlaybackState(e.PlayWhenReady);

    protected override void OnAppearing()
    {
        base.OnAppearing();
        SubscribeToViewModel();
        _pageVisible = true;
        _seenPortraitWhileVisible = false;
        _viewModel.SetHomeVisible(true);
        InlinePlayer.IsPlaybackActive = true;
        // Al volver a Inicio, lo seleccionado se queda en pausa
        // por donde iba, sin autorreproducir (pauta 51), salvo que
        // el ajuste de autorreproducción esté activado: entonces
        // ResumeInline reanuda y Play() lo reafirma (pauta 55).
        if (_viewModel.ResumeInline() || _viewModel.InlineIsPlaying)
        {
            InlinePlayer.Play();
        }

        // Spinner visible desde el primer frame al cambiar de
        // sección: se activa aquí, en el hilo de UI y antes de
        // lanzar la carga (como Cine/Series, pautas 30/31); el
        // EnterTab lo baja al terminar. Sin esto, el overlay solo
        // aparecía cuando la carga ya había cedido el hilo y en
        // cambios rápidos no llegaba a pintarse.
        _viewModel.IsBusy = true;
        _ = SafeFireAndForget.RunAsync(_viewModel.EnterHomeTabAsync(), _logger);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _pageVisible = false;
        UnsubscribeFromViewModel();
        _viewModel.SetHomeVisible(false);
        (TimeSpan position, TimeSpan duration) = InlinePlayer.GetPosition();
        if (duration > TimeSpan.Zero)
        {
            _viewModel.ReportInlinePosition(position, duration);
        }

        InlinePlayer.IsPlaybackActive = false;
        InlinePlayer.Pause();
        _viewModel.PauseInline();
    }

    // En horizontal el reproductor va a la izquierda y el contenido a la
    // derecha; en vertical todo apilado. Los grupos se ven 3 a la vez en
    // horizontal porque el panel derecho es estrecho y la fila tiene scroll.
    // Pauta 80: la barra con el título de lo que suena y el botón
    // «Pantalla completa» (NowPlayingBar) va fuera del ScrollView en las
    // dos orientaciones, fijada junto al reproductor: en vertical en la
    // fila entre el reproductor y el scroll, y en horizontal debajo del
    // reproductor en la columna izquierda, mientras el scroll ocupa la
    // columna derecha entera. Así el scroll solo mueve el contenido de
    // debajo (grupos, Ahora TV, Películas, Series) y el título y el botón
    // nunca se pierden.
    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        bool landscape = width > height;
        if (!landscape && _pageVisible)
        {
            _seenPortraitWhileVisible = true;
        }

        if (landscape == _landscape)
        {
            return;
        }

        bool enterFullscreen = HomeFullscreenPolicy.ShouldEnterFullscreen(
            width,
            height,
            _pageVisible,
            _seenPortraitWhileVisible,
            _viewModel.HasInlineChannel);
        _landscape = landscape;
        if (enterFullscreen)
        {
            // Pasar a horizontal en Inicio con algo seleccionado
            // pone pantalla completa por defecto (pauta 51):
            // cuenta el tamaño, así que también la pantalla
            // dividida en horizontal (decisión de David en la
            // revisión de la PR #7).
            _ = SafeFireAndForget.RunAsync(
                _viewModel.EnterInlineFullscreenCommand.ExecuteAsync(null),
                _logger);
        }
        if (landscape)
        {
            RootGrid.ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)];
            RootGrid.RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)];
            Grid.SetRow(PlayerArea, 0);
            Grid.SetColumn(PlayerArea, 0);
            Grid.SetRow(NowPlayingBar, 1);
            Grid.SetColumn(NowPlayingBar, 0);
            Grid.SetRow(ContentScroll, 0);
            Grid.SetColumn(ContentScroll, 1);
            Grid.SetRowSpan(ContentScroll, 2);
            Grid.SetRowSpan(LoadingOverlay, 2);
            Grid.SetColumnSpan(LoadingOverlay, 2);
            PlayerArea.HeightRequest = -1;
        }
        else
        {
            RootGrid.ColumnDefinitions = [new ColumnDefinition(GridLength.Star)];
            RootGrid.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)];
            Grid.SetRow(PlayerArea, 0);
            Grid.SetColumn(PlayerArea, 0);
            Grid.SetRow(NowPlayingBar, 1);
            Grid.SetColumn(NowPlayingBar, 0);
            Grid.SetRow(ContentScroll, 2);
            Grid.SetColumn(ContentScroll, 0);
            Grid.SetRowSpan(ContentScroll, 1);
            Grid.SetRowSpan(LoadingOverlay, 3);
            Grid.SetColumnSpan(LoadingOverlay, 1);
            PlayerArea.HeightRequest = 220;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Inline playback failed.")]
    private partial void LogInlinePlaybackFailed();
}
