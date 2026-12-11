using AmiIptvPlayer.App.Views.Controls;
using AmiIptvPlayer.Application.Ports;
using Android.Content;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using AndroidX.Media3.UI;
using Google.Common.Collect;
using Java.Interop;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Handlers;

namespace AmiIptvPlayer.App.Platforms.Android.Handlers;

// Manejador Android del ExoPlayerView (pauta 50): construye el ExoPlayer
// a mano con DefaultRenderersFactory en EXTENSION_RENDERER_MODE_ON, así
// la extensión FFmpeg del AAR de Jellyfin (proyecto
// AmiIptvPlayer.Media3.Ffmpeg) aporta decodificadores software de audio
// (AC-3/E-AC-3) cuando el dispositivo no tiene decodificador hardware.
// DefaultRenderersFactory carga esos renderers por reflexión; el código
// C# nunca llama a las clases FFmpeg. Todo es defensivo: ningún método
// lanza (null-checks y try/catch), para que un fallo del reproductor no
// pueda reventar la app como el NullReferenceException del primer play
// a pantalla completa (pauta 52).
// CA1001: el listener se libera en DisconnectHandler, que es el ciclo
// de vida del manejador en MAUI (el manejador nunca se Disposea).
#pragma warning disable CA1001
internal sealed class ExoPlayerViewHandler : ViewHandler<ExoPlayerView, PlayerView>, IExoPlayerViewHandler
{
    public static readonly IPropertyMapper<ExoPlayerView, ExoPlayerViewHandler> Mapper = new PropertyMapper<ExoPlayerView, ExoPlayerViewHandler>(ViewHandler.ViewMapper)
    {
        [nameof(ExoPlayerView.Source)] = MapSource,
        [nameof(ExoPlayerView.ShouldAutoPlay)] = MapShouldAutoPlay,
        [nameof(ExoPlayerView.ShouldShowPlaybackControls)] = MapShouldShowPlaybackControls,
        [nameof(ExoPlayerView.Aspect)] = MapAspect,
    };

    private IExoPlayer? _player;
    private PlayerListener? _listener;
    private string? _currentUrl;

    public ExoPlayerViewHandler() : base(Mapper)
    {
    }

    public void Play()
    {
        try
        {
            _player?.Play();
        }
        catch (Exception ex)
        {
            LogError("No se pudo reanudar la reproducción.", ex);
        }
    }

    public void Pause()
    {
        try
        {
            _player?.Pause();
        }
        catch (Exception ex)
        {
            LogError("No se pudo pausar la reproducción.", ex);
        }
    }

    public void Stop()
    {
        try
        {
            _player?.Stop();
        }
        catch (Exception ex)
        {
            LogError("No se pudo parar la reproducción.", ex);
        }
    }

    public void SeekTo(TimeSpan position)
    {
        IExoPlayer? player = _player;
        if (player is null || position < TimeSpan.Zero)
        {
            return;
        }

        try
        {
            player.SeekTo((long)position.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            LogError("No se pudo saltar a la posición pedida.", ex);
        }
    }

    public TimeSpan GetPosition()
    {
        IExoPlayer? player = _player;
        if (player is null)
        {
            return TimeSpan.Zero;
        }

        try
        {
            return TimeSpan.FromMilliseconds(Math.Max(0, player.CurrentPosition));
        }
        catch (Exception ex)
        {
            LogError("No se pudo leer la posición de reproducción.", ex);
            return TimeSpan.Zero;
        }
    }

    public TimeSpan GetDuration()
    {
        IExoPlayer? player = _player;
        if (player is null)
        {
            return TimeSpan.Zero;
        }

        try
        {
            long duration = player.Duration;
            return duration == C.TimeUnset ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Math.Max(0, duration));
        }
        catch (Exception ex)
        {
            LogError("No se pudo leer la duración del stream.", ex);
            return TimeSpan.Zero;
        }
    }

    protected override PlayerView CreatePlatformView()
    {
        Context? context = MauiContext?.Context;
        if (context is null)
        {
            throw new InvalidOperationException("The player handler has no MauiContext.");
        }

        var renderersFactory = new DefaultRenderersFactory(context);
        renderersFactory.SetExtensionRendererMode(DefaultRenderersFactory.ExtensionRendererModeOn);
        // ExoPlayer es una interfaz en Java: su Builder se bindea como
        // ExoPlayerBuilder y Build() devuelve IExoPlayer.
        var builder = new ExoPlayerBuilder(context);
        builder.SetRenderersFactory(renderersFactory);
        IExoPlayer player = builder.Build()
            ?? throw new InvalidOperationException("Could not build the ExoPlayer.");
        _player = player;
        _listener = new PlayerListener(this);
        player.AddListener(_listener);
        var playerView = new PlayerView(context)
        {
            Player = player,
            UseController = VirtualView.ShouldShowPlaybackControls,
        };
        ApplyAspect(playerView, VirtualView.Aspect);
        return playerView;
    }

    protected override void DisconnectHandler(PlayerView platformView)
    {
        try
        {
            if (_listener is not null)
            {
                _player?.RemoveListener(_listener);
                _listener.Dispose();
                _listener = null;
            }

            _player?.Release();
        }
        catch (Exception ex)
        {
            LogError("No se pudo liberar el reproductor.", ex);
        }

        _player = null;
        _currentUrl = null;
        base.DisconnectHandler(platformView);
    }

    private static void MapSource(ExoPlayerViewHandler handler, ExoPlayerView view) =>
        handler.ApplySource(view.Source);

    private static void MapShouldAutoPlay(ExoPlayerViewHandler handler, ExoPlayerView view)
    {
        try
        {
            if (handler._player is not null)
            {
                handler._player.PlayWhenReady = view.ShouldAutoPlay;
            }
        }
        catch (Exception ex)
        {
            handler.LogError("No se pudo aplicar el autoplay.", ex);
        }
    }

    private static void MapShouldShowPlaybackControls(ExoPlayerViewHandler handler, ExoPlayerView view)
    {
        try
        {
            handler.PlatformView.UseController = view.ShouldShowPlaybackControls;
        }
        catch (Exception ex)
        {
            handler.LogError("No se pudieron aplicar los controles de reproducción.", ex);
        }
    }

    private static void MapAspect(ExoPlayerViewHandler handler, ExoPlayerView view) =>
        handler.ApplyAspect(handler.PlatformView, view.Aspect);

    // Fuente nueva: se carga solo si la URL ha cambiado (un rebind de la
    // misma URL no reinicia el stream); vaciarla para el reproductor.
    // Una URL inválida no lanza: ExoPlayer falla de forma asíncrona y el
    // fallo llega como MediaFailed.
    private void ApplySource(string? url)
    {
        IExoPlayer? player = _player;
        if (player is null)
        {
            return;
        }

        try
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                _currentUrl = null;
                player.Stop();
                player.ClearMediaItems();
                return;
            }

            if (string.Equals(_currentUrl, url, StringComparison.Ordinal))
            {
                return;
            }

            _currentUrl = url;
            player.SetMediaItem(MediaItem.FromUri(global::Android.Net.Uri.Parse(url)));
            player.Prepare();
            if (VirtualView.ShouldAutoPlay)
            {
                player.Play();
            }
        }
        catch (Exception ex)
        {
            _currentUrl = null;
            LogError("No se pudo cargar el stream.", ex);
            VirtualView.RaiseMediaFailed(ex.Message);
        }
    }

    private void ApplyAspect(PlayerView playerView, Aspect aspect)
    {
        try
        {
            // Las constantes de modo de resize viven en
            // AspectRatioFrameLayout (Media3), no en PlayerView.
            playerView.ResizeMode = aspect switch
            {
                Aspect.AspectFill => AspectRatioFrameLayout.ResizeModeFill,
                Aspect.Fill => AspectRatioFrameLayout.ResizeModeZoom,
                _ => AspectRatioFrameLayout.ResizeModeFit,
            };
        }
        catch (Exception ex)
        {
            // El aspecto es cosmético: si no se puede aplicar, se deja
            // el modo por defecto del PlayerView, pero queda en el log.
            LogError("No se pudo aplicar el aspecto del reproductor.", ex);
        }
    }

    // El stream abrió: se avisa a la vista (apaga el spinner, limpia el
    // error) y se registra el códec de audio, para confirmar si el M+
    // es AC-3/E-AC-3 (pauta 50). Si ninguna pista de audio queda
    // seleccionada, ExoPlayer la ha descartado por falta de
    // decodificador: es el caso «vídeo sin sonido» (pauta 44a).
    private void OnStreamOpened()
    {
        LogAudioTrackMimeTypes();
        VirtualView.RaiseMediaOpened();
    }

    private void OnStreamFailed(string? errorMessage) =>
        VirtualView.RaiseMediaFailed(errorMessage);

    private void LogAudioTrackMimeTypes()
    {
        IExoPlayer? player = _player;
        if (player is null)
        {
            return;
        }

        try
        {
            Tracks? tracks = player.CurrentTracks;
            if (tracks?.Groups is null)
            {
                return;
            }

            // Tracks.Groups es una ImmutableList de Guava SIN genéricos:
            // recorrerla con foreach (TrackGroup) revienta con
            // InvalidCastException, porque el enumerador entrega los
            // elementos como Java.Lang.Object (pauta 54: el MIME de audio
            // nunca se registraba). Se recorre por índice con Size() y
            // Get(i), y cada elemento se convierte con TryJavaCast; si un
            // elemento no es un TrackGroup, se salta sin reventar.
            var mimes = new List<string>();
            ImmutableList groups = tracks.Groups;
            for (int g = 0; g < groups.Size(); g++)
            {
                if (!groups.Get(g).TryJavaCast<TrackGroup>(out TrackGroup? group) || group is null || group.Type != C.TrackTypeAudio)
                {
                    continue;
                }

                for (int i = 0; i < group.Length; i++)
                {
                    string? mime = group.GetFormat(i)?.SampleMimeType;
                    if (!string.IsNullOrWhiteSpace(mime))
                    {
                        mimes.Add(mime);
                    }
                }
            }

            bool anyAudioSelected = tracks.IsTypeSelected(C.TrackTypeAudio);

            if (mimes.Count == 0)
            {
                ResolveLogService().LogWarning("Reproducción", "El stream no trae pista de audio.");
            }
            else if (!anyAudioSelected)
            {
                ResolveLogService().LogWarning("Reproducción", $"Pista de audio sin decodificador disponible: {string.Join(", ", mimes)}.");
            }
            else
            {
                ResolveLogService().LogInfo("Reproducción", $"Pista de audio: {string.Join(", ", mimes)}.");
            }
        }
        catch (Exception ex)
        {
            LogError("No se pudo leer el códec de audio.", ex);
        }
    }

    private void LogError(string message, Exception exception) =>
        ResolveLogService().LogError("Reproducción", message, exception);

    private ILogService ResolveLogService()
    {
        try
        {
            return MauiContext?.Services.GetService<ILogService>() ?? NullLogService.Instance;
        }
        catch (Exception ex)
        {
            // No se puede registrar el fallo: lo que ha fallado es justo
            // la resolución del servicio de logs. Se devuelve el
            // servicio nulo, que no escribe nada.
            _ = ex;
            return NullLogService.Instance;
        }
    }

    // Escucha solo lo que usa la app: stream listo y error del
    // reproductor. El resto de métodos de IPlayerListener tienen
    // implementación por defecto en Java.
    private sealed class PlayerListener : Java.Lang.Object, IPlayerListener
    {
        // Player.STATE_READY (Media3): 1 idle, 2 buffering, 3 ready,
        // 4 ended. El binding no expone las constantes, así que va el
        // literal documentado.
        private const int StateReady = 3;

        private readonly ExoPlayerViewHandler _handler;

        public PlayerListener(ExoPlayerViewHandler handler)
        {
            _handler = handler;
        }

        public void OnPlaybackStateChanged(int playbackState)
        {
            if (playbackState == StateReady)
            {
                _handler.OnStreamOpened();
            }
        }

        public void OnPlayerError(PlaybackException? error) =>
            _handler.OnStreamFailed(error?.Message);
    }
}
#pragma warning restore CA1001
