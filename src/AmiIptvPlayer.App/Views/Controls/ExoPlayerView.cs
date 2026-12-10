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

    public Aspect Aspect
    {
        get => (Aspect)GetValue(AspectProperty);
        set => SetValue(AspectProperty, value);
    }

    // Posición y duración actuales, en vivo desde el reproductor
    // nativo; cero si aún no hay manejador o no hay stream.
    public TimeSpan Position => (Handler as IExoPlayerViewHandler)?.GetPosition() ?? TimeSpan.Zero;

    public TimeSpan Duration => (Handler as IExoPlayerViewHandler)?.GetDuration() ?? TimeSpan.Zero;

    // El stream abrió y ya se puede ver/escuchar: la página apaga el
    // spinner y limpia el error.
    public event EventHandler? MediaOpened;

    // El stream no se pudo cargar o decodificar: la página muestra el
    // mensaje en español y apaga el spinner.
    public event EventHandler<ExoPlayerMediaFailedEventArgs>? MediaFailed;

    public void Play() => (Handler as IExoPlayerViewHandler)?.Play();

    public void Pause() => (Handler as IExoPlayerViewHandler)?.Pause();

    public void Stop() => (Handler as IExoPlayerViewHandler)?.Stop();

    public void SeekTo(TimeSpan position) => (Handler as IExoPlayerViewHandler)?.SeekTo(position);

    internal void RaiseMediaOpened() => MediaOpened?.Invoke(this, EventArgs.Empty);

    internal void RaiseMediaFailed(string? errorMessage) =>
        MediaFailed?.Invoke(this, new ExoPlayerMediaFailedEventArgs(errorMessage));
}
