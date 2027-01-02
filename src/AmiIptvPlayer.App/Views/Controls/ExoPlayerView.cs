namespace AmiIptvPlayer.App.Views.Controls;

// Reproductor propio sobre ExoPlayer (Media3) con la extensión FFmpeg
// activada (pauta 50): sustituye al MediaElement del toolkit, que no
// deja inyectar renderers y por eso no podía decodificar AC-3/E-AC-3
// por software. La fuente es la URL del stream como string, nunca un
// MediaSource: así la cadena síncrona PlaybackChanged de los
// ViewModels no pasa por el toolkit y no puede reventar con el
// NullReferenceException del primer play a pantalla completa (pauta 52).
// Los métodos no lanzan si aún no hay manejador (p. ej. llamar a Play
// antes de que la vista se monte): no hacen nada.
public sealed class ExoPlayerView : View
{
    public static readonly BindableProperty SourceProperty = BindableProperty.Create(
        nameof(Source),
        typeof(string),
        typeof(ExoPlayerView),
        default(string?));

    public static readonly BindableProperty ShouldAutoPlayProperty = BindableProperty.Create(
        nameof(ShouldAutoPlay),
        typeof(bool),
        typeof(ExoPlayerView),
        true);

    public static readonly BindableProperty ShouldShowPlaybackControlsProperty = BindableProperty.Create(
        nameof(ShouldShowPlaybackControls),
        typeof(bool),
        typeof(ExoPlayerView),
        true);

    // Estado de reproducción que manda el coordinador (pauta 55): true
    // reproduce y false pausa el reproductor nativo, para que una pausa
    // del coordinador pare de verdad el sonido aunque la página no
    // llame a Pause() (antes la pausa solo conservaba la fuente y el
    // audio seguía). Por defecto true para que una vista sin este
    // binding conserve el autoplay de siempre; las páginas lo ligan al
    // ViewModel (InlineIsPlaying / FullscreenIsPlaying), que es false
    // en pausa y en el reproductor que no es el activo.
    public static readonly BindableProperty IsPlayingProperty = BindableProperty.Create(
        nameof(IsPlaying),
        typeof(bool),
        typeof(ExoPlayerView),
        true,
        propertyChanged: OnIsPlayingChanged);

    // Vistas reproduciendo ahora mismo (pauta de David, 2026-12-14):
    // mientras alguna reproduzca, la pantalla no se bloquea sola; en
    // pausa o parado vuelve el bloqueo automático. Hay dos vistas
    // (Inicio y pantalla completa) y la inactiva liga IsPlaying a
    // false, así que manda el conjunto, no la última que cambie.
    private static readonly HashSet<ExoPlayerView> PlayingViews = [];

    // Solo la vista de la página visible puede reproducir y
    // sincronizar con el coordinador. Las páginas son transient y
    // los ViewModels singleton: una Inicio recreada deja instancias
    // viejas ligadas a la misma fuente e IsPlaying, y todas
    // reaccionaban a cada cambio reclamando la reproducción y
    // pausándose entre sí en un bucle pausa/reanudar que inundaba
    // el log y acabó cerrando la app (registro de David del
    // 2026-12-15: 2.135 reclamos en segundos). La página lo activa
    // en OnAppearing y lo desactiva en OnDisappearing.
    public static readonly BindableProperty IsPlaybackActiveProperty = BindableProperty.Create(
        nameof(IsPlaybackActive),
        typeof(bool),
        typeof(ExoPlayerView),
        false);

    // Idiomas preferidos de Ajustes (pauta 51): el manejador los
    // aplica con TrackSelectionParameters al cargar cada fuente
    // (audio español y subtítulos desactivados por defecto).
    public static readonly BindableProperty PreferredAudioLanguageProperty = BindableProperty.Create(
        nameof(PreferredAudioLanguage),
        typeof(string),
        typeof(ExoPlayerView),
        "es");

    public static readonly BindableProperty PreferredSubtitleLanguageProperty = BindableProperty.Create(
        nameof(PreferredSubtitleLanguage),
        typeof(string),
        typeof(ExoPlayerView),
        "off");

    // Posición a retomar al cargar la fuente (pauta 51): por dónde
    // iba el VOD al pasar de Inicio a pantalla completa o al
    // volver. Null o cero, desde el principio.
    public static readonly BindableProperty ResumePositionProperty = BindableProperty.Create(
        nameof(ResumePosition),
        typeof(TimeSpan?),
        typeof(ExoPlayerView),
        default(TimeSpan?));

    public static readonly BindableProperty AspectProperty = BindableProperty.Create(
        nameof(Aspect),
        typeof(Aspect),
        typeof(ExoPlayerView),
        Aspect.AspectFit);

    public string? Source
    {
        get => (string?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public bool ShouldAutoPlay
    {
        get => (bool)GetValue(ShouldAutoPlayProperty);
        set => SetValue(ShouldAutoPlayProperty, value);
    }

    public bool ShouldShowPlaybackControls
    {
        get => (bool)GetValue(ShouldShowPlaybackControlsProperty);
        set => SetValue(ShouldShowPlaybackControlsProperty, value);
    }

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public bool IsPlaybackActive
    {
        get => (bool)GetValue(IsPlaybackActiveProperty);
        set => SetValue(IsPlaybackActiveProperty, value);
    }

    public string PreferredAudioLanguage
    {
        get => (string)GetValue(PreferredAudioLanguageProperty);
        set => SetValue(PreferredAudioLanguageProperty, value);
    }

    public string PreferredSubtitleLanguage
    {
        get => (string)GetValue(PreferredSubtitleLanguageProperty);
        set => SetValue(PreferredSubtitleLanguageProperty, value);
    }

    public TimeSpan? ResumePosition
    {
        get => (TimeSpan?)GetValue(ResumePositionProperty);
        set => SetValue(ResumePositionProperty, value);
    }

    public Aspect Aspect
    {
        get => (Aspect)GetValue(AspectProperty);
        set => SetValue(AspectProperty, value);
    }

    // El stream abrió y ya se puede ver/escuchar: la página apaga el
    // spinner y limpia el error.
    public event EventHandler? MediaOpened;

    // El stream no se pudo cargar o decodificar: la página muestra el
    // mensaje en español y apaga el spinner.
    public event EventHandler<ExoPlayerMediaFailedEventArgs>? MediaFailed;

    // El playWhenReady del reproductor nativo ha cambiado (botones
    // play/pausa de los controles del PlayerView, pauta 55): la página
    // lo reenvía al coordinador para que su estado y el del ExoPlayer
    // nunca discrepen.
    public event EventHandler<ExoPlayerPlayWhenReadyChangedEventArgs>? PlayWhenReadyChanged;

    // Posición/duración para el OSD (pauta 51), sondeada por la
    // vista mientras está activa.
    public event EventHandler<ExoPlayerPositionChangedEventArgs>? PositionChanged;

    // Pistas de audio/subtítulos del stream para las listas del OSD.
    public event EventHandler<ExoPlayerTracksChangedEventArgs>? TracksChanged;

    // El VOD terminó (pauta 51): siguiente capítulo automático si
    // es un episodio y el ajuste está activado.
    public event EventHandler? PlaybackEnded;

    public void Play()
    {
        SetKeepScreenOn(IsPlaybackActive);
        (Handler as IExoPlayerViewHandler)?.Play();
    }

    public void Pause()
    {
        SetKeepScreenOn(false);
        (Handler as IExoPlayerViewHandler)?.Pause();
    }

    public void Stop()
    {
        SetKeepScreenOn(false);
        (Handler as IExoPlayerViewHandler)?.Stop();
    }

    public void SeekTo(TimeSpan position) =>
        (Handler as IExoPlayerViewHandler)?.SeekTo(position);

    public void SelectAudioTrack(string trackId) =>
        (Handler as IExoPlayerViewHandler)?.SelectAudioTrack(trackId);

    public void SelectSubtitleTrack(string trackId) =>
        (Handler as IExoPlayerViewHandler)?.SelectSubtitleTrack(trackId);

    // Posición inmediata, para guardarla antes de salir o traspasar
    // el reproductor sin esperar al siguiente sondeo.
    public (TimeSpan Position, TimeSpan Duration) GetPosition() =>
        (Handler as IExoPlayerViewHandler)?.GetPosition() ?? (TimeSpan.Zero, TimeSpan.Zero);

    // Sondeo de posición para el OSD: solo mientras la vista es la
    // visible y hay fuente; una vista no activa nunca sondea ni
    // avisa (instancias viejas ligadas al ViewModel singleton).
    private IDispatcherTimer? _positionTimer;

    private void EnsurePositionTimer()
    {
        if (_positionTimer is not null)
        {
            return;
        }

        _positionTimer = Dispatcher.CreateTimer();
        _positionTimer.Interval = TimeSpan.FromMilliseconds(500);
        _positionTimer.Tick += (_, _) =>
        {
            if (!IsPlaybackActive || Source is null)
            {
                return;
            }

            (TimeSpan position, TimeSpan duration) = GetPosition();
            PositionChanged?.Invoke(
                this,
                new ExoPlayerPositionChangedEventArgs(position, duration));
        };
        _positionTimer.Start();
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Handler is null)
        {
            SetKeepScreenOn(false);
            _positionTimer?.Stop();
            _positionTimer = null;
        }
        else
        {
            EnsurePositionTimer();
        }
    }

    private static void OnIsPlayingChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is ExoPlayerView view)
        {
            view.SetKeepScreenOn(
                newValue is true && view.Source is not null && view.IsPlaybackActive);
        }
    }

    private void SetKeepScreenOn(bool playing)
    {
        if (playing)
        {
            PlayingViews.Add(this);
        }
        else
        {
            PlayingViews.Remove(this);
        }

        DeviceDisplay.Current.KeepScreenOn = PlayingViews.Count > 0;
    }

    internal void RaiseMediaOpened() => MediaOpened?.Invoke(this, EventArgs.Empty);

    internal void RaiseTracksChanged(
        IReadOnlyList<ViewModels.PlayerTrackOption> audioTracks,
        IReadOnlyList<ViewModels.PlayerTrackOption> subtitleTracks)
    {
        if (IsPlaybackActive)
        {
            TracksChanged?.Invoke(
                this,
                new ExoPlayerTracksChangedEventArgs(audioTracks, subtitleTracks));
        }
    }

    internal void RaisePlaybackEnded()
    {
        if (IsPlaybackActive)
        {
            PlaybackEnded?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void RaiseMediaFailed(string? errorMessage) =>
        MediaFailed?.Invoke(this, new ExoPlayerMediaFailedEventArgs(errorMessage));

    internal void RaisePlayWhenReadyChanged(bool playWhenReady)
    {
        // Pausar desde los controles nativos también libera la
        // pantalla; reanudar la vuelve a mantener encendida.
        SetKeepScreenOn(playWhenReady && Source is not null);
        PlayWhenReadyChanged?.Invoke(this, new ExoPlayerPlayWhenReadyChangedEventArgs(playWhenReady));
    }
}
