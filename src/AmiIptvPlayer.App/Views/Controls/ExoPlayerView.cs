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

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Handler is null)
        {
            SetKeepScreenOn(false);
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
