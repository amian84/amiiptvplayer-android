using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views.Controls;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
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
// C# nunca llama a las clases FFmpeg. Casi todo es defensivo
// (null-checks y try/catch), para que un fallo del reproductor no
// pueda reventar la app como el NullReferenceException del primer play
// a pantalla completa (pauta 52). La única excepción es
// CreatePlatformView, que falla rápido si no hay MauiContext o el
// ExoPlayer no se puede construir: sin reproductor no hay vista que
// mostrar y seguir con un manejador a medias sería peor.
// CA1001: el listener se libera en DisconnectHandler, que es el ciclo
// de vida del manejador en MAUI (el manejador nunca se Disposea).
#pragma warning disable CA1001
internal sealed class ExoPlayerViewHandler : ViewHandler<ExoPlayerView, PlayerView>, IExoPlayerViewHandler
{
    public static readonly IPropertyMapper<ExoPlayerView, ExoPlayerViewHandler> Mapper = new PropertyMapper<ExoPlayerView, ExoPlayerViewHandler>(ViewHandler.ViewMapper)
    {
        [nameof(ExoPlayerView.Source)] = MapSource,
        [nameof(ExoPlayerView.IsPlaying)] = MapIsPlaying,
        [nameof(ExoPlayerView.ShouldShowPlaybackControls)] = MapShouldShowPlaybackControls,
        [nameof(ExoPlayerView.Aspect)] = MapAspect,
        [nameof(ExoPlayerView.IsPlaybackActive)] = MapIsPlaybackActive,
        [nameof(ExoPlayerView.PreferredAudioLanguage)] = MapTrackPreferences,
        [nameof(ExoPlayerView.PreferredSubtitleLanguage)] = MapTrackPreferences,
    };

    // Reproductor que está sonando (pauta 55): solo puede haber un
    // ExoPlayer sonando en toda la app. Los ViewModels son singleton y
    // las páginas transient, así que una página sacada de la pila (o una
    // Inicio recreada) puede conservar su ExoPlayerView ligado a la
    // misma fuente: al asignarse la fuente, las dos vistas reproducían
    // a la vez y la pausa de la visible no paraba el audio de la otra.
    // Cada manejador que empieza a reproducir reclama el puesto y pausa
    // al anterior, sea de la página que sea; es la garantía última de
    // reproducción única, por debajo del coordinador. Referencia débil:
    // un manejador ya liberado no retiene nada.
    private static readonly object ActiveHandlerLock = new();
    private static WeakReference<ExoPlayerViewHandler>? _activeHandler;

    private IExoPlayer? _player;
    private PlayerListener? _listener;
    private string? _currentUrl;

    // El códec de audio ya se registró para la fuente actual (pauta 55):
    // OnTracksChanged puede dispararse varias veces por stream y el log
    // solo debe salir una vez por fuente.
    private bool _audioTracksLogged;

    public ExoPlayerViewHandler() : base(Mapper)
    {
    }

    public void Play()
    {
        // Vista de una página ya no visible (instancia vieja ligada
        // al ViewModel singleton): nunca reproduce ni reclama.
        if (!VirtualView.IsPlaybackActive)
        {
            return;
        }

        try
        {
            ClaimPlayback();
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
            ReleasePlaybackClaim();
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
            ReleasePlaybackClaim();
            _player?.Stop();
        }
        catch (Exception ex)
        {
            LogError("No se pudo parar la reproducción.", ex);
        }
    }

    // Seek de la barra del OSD (pauta 51), solo VOD: la página no
    // lo pide en directo (no hay barra).
    public void SeekTo(TimeSpan position)
    {
        if (!VirtualView.IsPlaybackActive)
        {
            return;
        }

        try
        {
            _player?.SeekTo(Math.Max(0, (long)position.TotalMilliseconds));
        }
        catch (Exception ex)
        {
            LogError("No se pudo buscar la posición en el vídeo.", ex);
        }
    }

    // Pista de audio elegida en la lista del OSD: override exacto
    // de grupo+pista, así vale aunque haya dos pistas en el mismo
    // idioma.
    public void SelectAudioTrack(string trackId) => SelectTrack(trackId, C.TrackTypeAudio);

    // Subtítulos elegidos en la lista: «off» desactiva el tipo de
    // texto entero; otra opción pone su override y lo reactiva.
    public void SelectSubtitleTrack(string trackId)
    {
        if (trackId == PlayerTrackOption.SubtitlesOffId)
        {
            try
            {
                IExoPlayer? player = _player;
                if (player is null || !VirtualView.IsPlaybackActive)
                {
                    return;
                }

                if (player.TrackSelectionParameters?.BuildUpon() is not { } builder)
                {
                    return;
                }

                builder.SetTrackTypeDisabled(C.TrackTypeText, true);
                player.TrackSelectionParameters = builder.Build();
                RaiseTracks();
            }
            catch (Exception ex)
            {
                LogError("No se pudieron desactivar los subtítulos.", ex);
            }

            return;
        }

        SelectTrack(trackId, C.TrackTypeText);
    }

    public (TimeSpan Position, TimeSpan Duration) GetPosition()
    {
        try
        {
            IExoPlayer? player = _player;
            if (player is null || _currentUrl is null)
            {
                return (TimeSpan.Zero, TimeSpan.Zero);
            }

            long positionMs = Math.Max(0, player.CurrentPosition);
            long durationMs = player.Duration;
            // En directo (o aún sin duración) Media3 devuelve
            // C.TIME_UNSET: el OSD enseña «EN VIVO», sin barra.
            TimeSpan duration = durationMs > 0 && !player.IsCurrentMediaItemLive
                ? TimeSpan.FromMilliseconds(durationMs)
                : TimeSpan.Zero;
            return (TimeSpan.FromMilliseconds(positionMs), duration);
        }
        catch (Exception ex)
        {
            LogError("No se pudo leer la posición del vídeo.", ex);
            return (TimeSpan.Zero, TimeSpan.Zero);
        }
    }

    private void SelectTrack(string trackId, int trackType)
    {
        try
        {
            IExoPlayer? player = _player;
            if (player is null || !VirtualView.IsPlaybackActive)
            {
                return;
            }

            string[] parts = trackId.Split(':');
            if (parts.Length != 2
                || !int.TryParse(parts[0], out int groupIndex)
                || !int.TryParse(parts[1], out int trackIndex)
                || player.CurrentTracks?.Groups is not { } groups
                || groupIndex < 0
                || groupIndex >= groups.Size()
                || !groups.Get(groupIndex).TryJavaCast<Tracks.Group>(out Tracks.Group? group)
                || group is null
                || trackIndex < 0
                || trackIndex >= group.Length)
            {
                return;
            }

            if (player.TrackSelectionParameters?.BuildUpon() is not { } builder)
            {
                return;
            }

            builder.SetTrackTypeDisabled(trackType, false);
            builder.SetOverrideForType(new TrackSelectionOverride(group.MediaTrackGroup, trackIndex));
            player.TrackSelectionParameters = builder.Build();
            RaiseTracks();
        }
        catch (Exception ex)
        {
            LogError("No se pudo cambiar la pista.", ex);
        }
    }

    // Idiomas preferidos de Ajustes (pauta 51) con
    // TrackSelectionParameters: audio preferido y subtítulos
    // preferidos o tipo de texto desactivado. Se aplica al cargar
    // cada fuente, limpiando los overrides manuales de la
    // anterior: cambiar idioma o subtítulos en la lista vale
    // solo para esa reproducción y la siguiente coge los valores
    // por defecto (decisión de David en la revisión de la PR #7).
    private void ApplyTrackPreferences(bool clearManualOverrides)
    {
        try
        {
            IExoPlayer? player = _player;
            if (player is null)
            {
                return;
            }

            if (player.TrackSelectionParameters?.BuildUpon() is not { } builder)
            {
                return;
            }

            if (clearManualOverrides)
            {
                builder.ClearOverridesOfType(C.TrackTypeAudio);
                builder.ClearOverridesOfType(C.TrackTypeText);
            }

            builder.SetPreferredAudioLanguage(
                TrackLanguages.NormalizeAudioCode(VirtualView.PreferredAudioLanguage));
            string subtitles = TrackLanguages.NormalizeSubtitleCode(
                VirtualView.PreferredSubtitleLanguage);
            if (subtitles == TrackLanguages.SubtitlesOffCode)
            {
                builder.SetTrackTypeDisabled(C.TrackTypeText, true);
            }
            else
            {
                builder.SetTrackTypeDisabled(C.TrackTypeText, false);
                builder.SetPreferredTextLanguage(subtitles);
            }

            player.TrackSelectionParameters = builder.Build();
        }
        catch (Exception ex)
        {
            LogError("No se pudieron aplicar los idiomas preferidos.", ex);
        }
    }

    private static void MapTrackPreferences(ExoPlayerViewHandler handler, ExoPlayerView view)
    {
        _ = view;
        // La preferencia de Ajustes cambió: con una fuente ya
        // cargada no se reaplica, porque desharía la elección
        // manual de la lista (o cambiaría lo que se ve en pausa);
        // vale para la siguiente película o canal, al cargar su
        // fuente. Sin fuente cargada se deja puesta para esa
        // primera carga.
        if (TrackPreferencePolicy.ShouldApplySettingsChange(
                hasLoadedSource: handler._currentUrl is not null))
        {
            handler.ApplyTrackPreferences(clearManualOverrides: false);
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
            // OSD propio (pauta 51): los controles de serie de
            // ExoPlayer quedan desactivados siempre; los pone la
            // app superpuestos sobre el vídeo.
            UseController = false,
        };
        ApplyAspect(playerView, VirtualView.Aspect);
        return playerView;
    }

    protected override void DisconnectHandler(PlayerView platformView)
    {
        // Cada paso va en su propio try: si quitar el listener o parar
        // lanza, el resto (y sobre todo Release) se ejecuta igual. Con
        // un solo try, una excepción temprana dejaba el ExoPlayer sin
        // liberar y potencialmente sonando desacoplado de la vista.
        IExoPlayer? player = _player;
        PlayerListener? listener = _listener;
        ReleaseStep(ReleasePlaybackClaim, "No se pudo soltar el reclamo de reproducción.");
        if (listener is not null)
        {
            ReleaseStep(() => player?.RemoveListener(listener), "No se pudo quitar el listener del reproductor.");
            try
            {
                listener.Dispose();
            }
            catch (Exception ex)
            {
                LogError("No se pudo liberar el listener del reproductor.", ex);
            }
            finally
            {
                _listener = null;
            }
        }

        // Parar y vaciar antes de liberar (pauta 55): un manejador
        // desconectado no puede seguir sonando ni conservar la fuente
        // para resucitar si la vista se vuelve a montar.
        ReleaseStep(() => platformView.Player = null, "No se pudo desacoplar el reproductor de la vista.");
        try
        {
            ReleaseStep(() => player?.Stop(), "No se pudo parar el reproductor al liberarlo.");
            ReleaseStep(() => player?.ClearMediaItems(), "No se pudo vaciar el reproductor al liberarlo.");
        }
        finally
        {
            ReleaseStep(() => player?.Release(), "No se pudo liberar el reproductor.");
            _player = null;
            _currentUrl = null;
            _audioTracksLogged = false;
        }

        base.DisconnectHandler(platformView);
    }

    // Un paso de la liberación en DisconnectHandler: si lanza, queda en
    // el log y los demás pasos se ejecutan igual.
    private void ReleaseStep(Action step, string errorMessage)
    {
        try
        {
            step();
        }
        catch (Exception ex)
        {
            LogError(errorMessage, ex);
        }
    }

    private static void MapSource(ExoPlayerViewHandler handler, ExoPlayerView view) =>
        handler.ApplySource(view.Source);

    // Al activarse la vista (su página aparece) se re-aplica la
    // fuente: mientras estaba inactiva no se cargó nada (instancia
    // vieja ligada al ViewModel singleton), así que sin esto la
    // vista visible quedaría muda si la fuente cambió estando
    // fuera. Al desactivarse se pausa en el acto, sin esperar a
    // que la página llame a Pause/Stop.
    private static void MapIsPlaybackActive(ExoPlayerViewHandler handler, ExoPlayerView view)
    {
        if (view.IsPlaybackActive)
        {
            handler.ApplySource(view.Source);
        }
        else
        {
            handler.PauseFromClaim();
        }
    }

    // IsPlaying es el estado que manda el coordinador (pauta 55):
    // false pausa el reproductor nativo de verdad y true lo reproduce,
    // así la pausa del coordinador para el sonido aunque la página no
    // llame a Pause(). Antes ShouldAutoPlay se mapeaba a PlayWhenReady
    // y cualquier remapeo resucitaba un reproductor pausado; el
    // autoplay ahora solo se aplica al cargar una fuente nueva
    // (ApplySource), nunca al remapear propiedades.
    private static void MapIsPlaying(ExoPlayerViewHandler handler, ExoPlayerView view)
    {
        if (view.IsPlaying)
        {
            handler.Play();
        }
        else
        {
            handler.Pause();
        }
    }

    private static void MapShouldShowPlaybackControls(ExoPlayerViewHandler handler, ExoPlayerView view)
    {
        try
        {
            // OSD propio (pauta 51): nunca los controles de serie,
            // diga lo que diga la propiedad heredada.
            _ = view;
            handler.PlatformView.UseController = false;
        }
        catch (Exception ex)
        {
            handler.LogError("No se pudieron aplicar los controles de reproducción.", ex);
        }
    }

    private static void MapAspect(ExoPlayerViewHandler handler, ExoPlayerView view)
    {
        try
        {
            // PlatformView se evalúa dentro del try, como en
            // MapShouldShowPlaybackControls: si el manejador aún no
            // tiene vista de plataforma, no debe lanzar fuera.
            handler.ApplyAspect(handler.PlatformView, view.Aspect);
        }
        catch (Exception ex)
        {
            handler.LogError("No se pudo aplicar el aspecto del reproductor.", ex);
        }
    }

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
                _audioTracksLogged = false;
                ReleasePlaybackClaim();
                player.Stop();
                player.ClearMediaItems();
                return;
            }

            if (!VirtualView.IsPlaybackActive)
            {
                // Vista no visible: no se carga ni bufferiza el
                // stream (cada instancia vieja descargaba el suyo
                // en cada cambio de fuente) y sus eventos no deben
                // ensuciar la UI de la visible. _currentUrl no se
                // toca: al activarse, MapIsPlaybackActive re-aplica
                // la fuente y se carga entonces.
                ReleasePlaybackClaim();
                player.Pause();
                return;
            }

            if (string.Equals(_currentUrl, url, StringComparison.Ordinal))
            {
                // Misma fuente: no se reinicia el stream, pero el estado
                // se reafirma (pauta 55) con el mismo criterio que una
                // fuente nueva: solo suena si ShouldAutoPlay e IsPlaying
                // lo piden; en caso contrario el nativo se pausa aunque
                // la fuente no cambie.
                if (VirtualView.IsPlaybackActive && VirtualView.ShouldAutoPlay && VirtualView.IsPlaying)
                {
                    ClaimPlayback();
                    player.Play();
                }
                else
                {
                    ReleasePlaybackClaim();
                    player.Pause();
                }

                return;
            }

            _currentUrl = url;
            _audioTracksLogged = false;
            ApplyTrackPreferences(clearManualOverrides: true);
            player.SetMediaItem(MediaItem.FromUri(global::Android.Net.Uri.Parse(url)));
            player.Prepare();
            // Retomar por donde iba (pauta 51): solo si la vista
            // trae posición guardada de un VOD; en directo el
            // ViewModel no la pasa.
            if (VirtualView.ResumePosition is { } resume && resume > TimeSpan.FromSeconds(2))
            {
                player.SeekTo((long)resume.TotalMilliseconds);
            }
            if (VirtualView.IsPlaybackActive && VirtualView.ShouldAutoPlay && VirtualView.IsPlaying)
            {
                ClaimPlayback();
                player.Play();
            }
            else
            {
                ReleasePlaybackClaim();
                player.Pause();
            }
        }
        catch (Exception ex)
        {
            _currentUrl = null;
            LogError("No se pudo cargar el stream.", ex);
            if (VirtualView.IsPlaybackActive)
            {
                VirtualView.RaiseMediaFailed(ex.Message);
            }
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

    // Reclama ser el único reproductor sonando (pauta 55): pausa el
    // ExoPlayer del manejador que sonaba antes, sea de la página que
    // sea (una página sacada de la pila o una Inicio recreada pueden
    // conservar su vista ligada a la misma fuente singleton).
    private void ClaimPlayback()
    {
        ExoPlayerViewHandler? previous = null;
        lock (ActiveHandlerLock)
        {
            if (_activeHandler is not null
                && _activeHandler.TryGetTarget(out ExoPlayerViewHandler? active)
                && !ReferenceEquals(active, this))
            {
                previous = active;
            }

            _activeHandler = new WeakReference<ExoPlayerViewHandler>(this);
        }

        if (previous is not null)
        {
            previous.PauseFromClaim();
            ResolveLogService().LogInfo(
                "Reproducción",
                "Otro reproductor estaba sonando y se ha pausado: solo suena uno.");
        }
    }

    private void ReleasePlaybackClaim()
    {
        lock (ActiveHandlerLock)
        {
            if (_activeHandler is not null
                && _activeHandler.TryGetTarget(out ExoPlayerViewHandler? active)
                && ReferenceEquals(active, this))
            {
                _activeHandler = null;
            }
        }
    }

    // Pausa impuesta por el reclamo de otro reproductor: para el sonido
    // sin tocar el estado del coordinador (quien reclama ya es el
    // reproductor activo según el coordinador).
    private void PauseFromClaim()
    {
        try
        {
            _player?.Pause();
        }
        catch (Exception ex)
        {
            LogError("No se pudo pausar el reproductor anterior.", ex);
        }
    }

    // El stream abrió: se avisa a la vista (apaga el spinner, limpia el
    // error). El códec de audio se registra en OnTracksChanged
    // (pauta 55), no aquí: al llegar a STATE_READY las pistas pueden no
    // estar aún disponibles y salía el aviso falso «El stream no trae
    // pista de audio» aunque el sonido funcionaba. Aquí solo se
    // intenta como respaldo, y solo si ya hay pistas que mirar.
    private void OnStreamOpened()
    {
        // Una instancia vieja que abre no debe limpiar el error ni
        // apagar el spinner de la vista visible.
        if (!VirtualView.IsPlaybackActive)
        {
            return;
        }

        LogAudioTrackMimeTypes();
        VirtualView.RaiseMediaOpened();
    }

    // Las pistas del stream ya se conocen (pauta 55): es el momento de
    // registrar el códec de audio y de avisar si ninguna pista de audio
    // queda seleccionada (ExoPlayer la ha descartado por falta de
    // decodificador, el caso «vídeo sin sonido» de la pauta 44a).
    private void OnTracksChanged()
    {
        LogAudioTrackMimeTypes();
        RaiseTracks();
    }

    // Pistas para las listas del OSD (pauta 51): audio y texto del
    // stream con etiqueta en español y cuál está seleccionada.
    // Groups es la ImmutableList sin genéricos de Guava: por
    // índice con TryJavaCast, como el log de códec (pauta 54).
    private void RaiseTracks()
    {
        IExoPlayer? player = _player;
        if (player is null || !VirtualView.IsPlaybackActive)
        {
            return;
        }

        try
        {
            var audio = new List<PlayerTrackOption>();
            var subtitles = new List<PlayerTrackOption>();
            Tracks? tracks = player.CurrentTracks;
            if (tracks?.Groups is { } groups)
            {
                for (int g = 0; g < groups.Size(); g++)
                {
                    if (!groups.Get(g).TryJavaCast<Tracks.Group>(out Tracks.Group? group) || group is null)
                    {
                        continue;
                    }

                    if (group.Type is not (C.TrackTypeAudio or C.TrackTypeText))
                    {
                        continue;
                    }

                    for (int i = 0; i < group.Length; i++)
                    {
                        Format? format = group.GetTrackFormat(i);
                        string label = TrackLabel(format);
                        var option = new PlayerTrackOption(
                            $"{g}:{i}",
                            label,
                            group.IsTrackSelected(i));
                        (group.Type == C.TrackTypeAudio ? audio : subtitles).Add(option);
                    }
                }
            }

            if (subtitles.Count > 0)
            {
                bool anySelected = subtitles.Any(track => track.IsSelected);
                subtitles.Insert(
                    0,
                    new PlayerTrackOption(
                        PlayerTrackOption.SubtitlesOffId,
                        "Desactivados",
                        !anySelected));
            }

            VirtualView.RaiseTracksChanged(
                DeduplicateLabels(audio),
                DeduplicateLabels(subtitles));
        }
        catch (Exception ex)
        {
            LogError("No se pudieron leer las pistas del stream.", ex);
        }
    }

    private static string TrackLabel(Format? format)
    {
        string language = TrackLanguages.LabelForTrackLanguage(format?.Language);
        string? label = format?.Label;
        return !string.IsNullOrWhiteSpace(label)
            && !string.Equals(label, language, StringComparison.OrdinalIgnoreCase)
            ? $"{language} · {label}"
            : language;
    }

    // Dos pistas con la misma etiqueta se numeran para poder
    // distinguirlas en la lista.
    private static List<PlayerTrackOption> DeduplicateLabels(List<PlayerTrackOption> tracks)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var result = new List<PlayerTrackOption>(tracks.Count);
        foreach (PlayerTrackOption track in tracks)
        {
            seen.TryGetValue(track.Label, out int count);
            seen[track.Label] = count + 1;
            result.Add(count == 0 ? track : track with { Label = $"{track.Label} ({count + 1})" });
        }

        return result;
    }

    private void OnPlaybackEnded()
    {
        if (VirtualView.IsPlaybackActive)
        {
            VirtualView.RaisePlaybackEnded();
        }
    }

    // Los controles nativos han cambiado playWhenReady (pauta 55): se
    // avisa a la vista para que la página sincronice el coordinador.
    // Solo el manejador que reclama la reproducción puede sincronizar:
    // la pausa impuesta a un reproductor duplicado por el reclamo de
    // otro no debe llegar al coordinador (pausaría al que sí suena), y
    // un play nativo en un duplicado mientras otro suena se para en el
    // acto sin tocar el estado único.
    private void OnPlayWhenReadyChanged(bool playWhenReady)
    {
        // Vista no visible: su play/pause nativo no sincroniza con
        // el coordinador (era la mitad del bucle pausa/reanudar de
        // las instancias viejas de Inicio); si intentaba sonar, se
        // para en el acto.
        if (!VirtualView.IsPlaybackActive)
        {
            if (playWhenReady)
            {
                PauseFromClaim();
            }

            return;
        }

        bool isClaimHolder = IsClaimHolder();
        bool anotherIsClaimHolder = !isClaimHolder && HasClaimHolder();
        if (anotherIsClaimHolder)
        {
            if (playWhenReady)
            {
                PauseFromClaim();
            }

            return;
        }

        if (playWhenReady)
        {
            ClaimPlayback();
        }
        else if (!isClaimHolder)
        {
            // Pausa sin reclamo: no es el usuario pausando el que
            // suena, es un reproductor duplicado al que se le impuso
            // la pausa; no debe llegar al coordinador.
            return;
        }
        else
        {
            ReleasePlaybackClaim();
        }

        VirtualView.RaisePlayWhenReadyChanged(playWhenReady);
    }

    private bool IsClaimHolder()
    {
        lock (ActiveHandlerLock)
        {
            return _activeHandler is not null
                && _activeHandler.TryGetTarget(out ExoPlayerViewHandler? active)
                && ReferenceEquals(active, this);
        }
    }

    private static bool HasClaimHolder()
    {
        lock (ActiveHandlerLock)
        {
            return _activeHandler is not null
                && _activeHandler.TryGetTarget(out ExoPlayerViewHandler? active)
                && active is not null;
        }
    }

    private void OnStreamFailed(string? errorMessage)
    {
        // Una instancia vieja que falla no debe poner error ni
        // crear notificación si la visible reproduce bien.
        if (VirtualView.IsPlaybackActive)
        {
            VirtualView.RaiseMediaFailed(errorMessage);
        }
    }

    private void LogAudioTrackMimeTypes()
    {
        IExoPlayer? player = _player;
        if (player is null || _audioTracksLogged || _currentUrl is null)
        {
            return;
        }

        try
        {
            Tracks? tracks = player.CurrentTracks;
            if (tracks?.Groups is null || tracks.Groups.Size() == 0)
            {
                // Aún no hay pistas que mirar: no se avisa de nada y se
                // espera a OnTracksChanged (pauta 55: el aviso salía en
                // falso porque se miraba antes de que hubiera pistas).
                return;
            }

            _audioTracksLogged = true;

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

    // Escucha solo lo que usa la app: stream listo, error del
    // reproductor, pistas conocidas y playWhenReady (pauta 55). El
    // resto de métodos de IPlayerListener tienen implementación por
    // defecto en Java.
    private sealed class PlayerListener : Java.Lang.Object, IPlayerListener
    {
        // Player.STATE_READY (Media3): 1 idle, 2 buffering, 3 ready,
        // 4 ended. El binding no expone las constantes, así que va el
        // literal documentado.
        private const int StateReady = 3;

        private const int StateEnded = 4;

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
            else if (playbackState == StateEnded)
            {
                _handler.OnPlaybackEnded();
            }
        }

        public void OnPlayerError(PlaybackException? error) =>
            _handler.OnStreamFailed(error?.Message);

        public void OnTracksChanged(Tracks? tracks) => _handler.OnTracksChanged();

        public void OnPlayWhenReadyChanged(bool playWhenReady, int reason) =>
            _handler.OnPlayWhenReadyChanged(playWhenReady);
    }
}
#pragma warning restore CA1001
