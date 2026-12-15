using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views.Controls;
using Microsoft.Extensions.Logging;

#if ANDROID
using AmiIptvPlayer.App.Platforms.Android;
using AndroidX.Media3.UI;
#endif

namespace AmiIptvPlayer.App.Views;

public sealed partial class PlayerPage : ContentPage, IQueryAttributable
{
    private readonly PlayerViewModel _viewModel;
    private readonly ILogger<PlayerPage> _logger;
    private string? _originRoute;
    private bool _exiting;

#if ANDROID
    // PlayerView de ExoPlayer del ExoPlayerView, para enganchar su
    // botón de pantalla completa (ver HookFullscreenButton).
    private PlayerView? _playerView;
    private bool _fullscreenHooked;
#endif

    public PlayerPage(PlayerViewModel viewModel, ILogger<PlayerPage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        BindingContext = viewModel;
        // Sin estas suscripciones el fallo de ExoPlayer nunca llegaba a
        // la UI y el reproductor se quedaba en negro sin decir nada
        // (pauta 26: canales M+ con códec sin decodificador).
        PlayerElement.MediaFailed += OnMediaFailed;
        PlayerElement.MediaOpened += OnMediaOpened;
        // Pauta 55: los botones play/pausa de los controles nativos
        // actúan sobre el ExoPlayer sin pasar por el coordinador; este
        // evento sincroniza el estado único con el reproductor real.
        PlayerElement.PlayWhenReadyChanged += OnPlayWhenReadyChanged;
    }

    // El stream no se pudo cargar o decodificar: el ViewModel muestra el
    // mensaje en la página y apaga el spinner.
    private void OnMediaFailed(object? sender, ExoPlayerMediaFailedEventArgs e) =>
        _viewModel.ReportPlaybackFailure(e.ErrorMessage);

    // El stream abrió: se apaga el spinner y se limpia cualquier error
    // anterior.
    private void OnMediaOpened(object? sender, EventArgs e) => _viewModel.ReportPlaybackOpened();

    private void OnPlayWhenReadyChanged(object? sender, ExoPlayerPlayWhenReadyChangedEventArgs e) =>
        _viewModel.ReportFullscreenNativePlaybackState(e.PlayWhenReady);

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
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Cada aparición es una salida nueva: si esta instancia
        // quedó en la pila tras salir y reaparece, el atrás no debe
        // tragarse por el _exiting de la salida anterior.
        _exiting = false;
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

        HookFullscreenButton();
#endif
        // Igual que en Inicio (pauta 55): si el coordinador ya decía
        // que sonaba pero el nativo estaba parado, Play() lo reafirma.
        if (_viewModel.ResumeFullscreen() || _viewModel.FullscreenIsPlaying)
        {
            PlayerElement.Play();
        }
    }

    // Botón atrás de Android y gesto atrás: cierran el reproductor y
    // vuelven a la sección desde la que se abrió (Canales, Inicio,
    // Guía...). Al devolver true Shell no hace Pop: el Pop lo hace
    // ExitPlayerAsync con la ruta de origen guardada.
    protected override bool OnBackButtonPressed()
    {
        _ = SafeFireAndForget.RunAsync(ExitPlayerAsync(), _logger);
        return true;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        PlayerElement.IsPlaybackActive = false;
        // Al salir del reproductor se para de verdad (pauta 45): Stop
        // del elemento nativo y StopAll del coordinador, que además vacía
        // la fuente del ViewModel. Solo pausar conservaba la fuente y un
        // cambio posterior de fuente podía reactivar el reproductor de
        // una página ya sacada de la pila, dejando el audio sonando al
        // volver a Guía o al ir a Inicio. El canal se conserva en el
        // coordinador para reanudarlo al volver a una vista con
        // reproductor, y el error se limpia para no dejarlo pegado
        // (pauta 37).
        PlayerElement.Stop();
        _viewModel.StopFullscreen();
        RestoreChromeAndOrientation();
    }

    // Restaura barra de navegación, menú lateral y orientación
    // normal. Idempotente: lo llaman la salida explícita (antes de
    // navegar, pauta 76) y OnDisappearing, llegue o no a dispararse
    // al cambiar de sección.
    private void RestoreChromeAndOrientation()
    {
#if ANDROID
        UnhookFullscreenButton();
#endif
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

#if ANDROID
    // Botón de pantalla completa de los controles del propio reproductor:
    // el PlayerView de ExoPlayer lo gestiona en privado y solo reparenta
    // la vista dentro de la ventana; en esta app, que ya es a pantalla
    // completa, salir con ese botón no cambiaba nada visible y el usuario
    // seguía en el reproductor (pauta 27). Se engancha el evento público
    // del PlayerView (PlayerView.FullscreenButtonClick, con isFullscreen
    // en P0): al salir (false) se cierra la página como con el botón
    // atrás; al entrar (true) no se hace nada, la página ya es a pantalla
    // completa. Con el ExoPlayerView propio, el PlayerView es
    // directamente la vista de plataforma del manejador: ya no hay que
    // buscarlo en la jerarquía como con el MediaElement del toolkit.
    // Si no se encuentra, se registra y la salida sigue siendo el atrás
    // del sistema.
    private void HookFullscreenButton()
    {
        if (_fullscreenHooked)
        {
            return;
        }

        if (PlayerElement.Handler?.PlatformView is not PlayerView playerView)
        {
            LogFullscreenHookFailed();
            return;
        }

        _playerView = playerView;
        _playerView.FullscreenButtonClick += OnPlayerFullscreenButtonClick;
        _fullscreenHooked = true;
    }

    private void UnhookFullscreenButton()
    {
        if (_playerView is not null)
        {
            _playerView.FullscreenButtonClick -= OnPlayerFullscreenButtonClick;
            _playerView = null;
        }

        _fullscreenHooked = false;
    }

    private void OnPlayerFullscreenButtonClick(object? sender, PlayerView.FullscreenButtonClickEventArgs e)
    {
        if (!e.P0)
        {
            _ = SafeFireAndForget.RunAsync(ExitPlayerAsync(), _logger);
        }
    }
#endif

    // Salida del reproductor (pautas 27 y 76): primero se para la
    // reproducción y se restaura la orientación normal aquí mismo,
    // sin depender de que OnDisappearing se dispare al navegar (al
    // salir de una película quedaba en horizontal y sonando en
    // segundo plano), y después se navega a donde estaba el usuario:
    // Pop a la ficha si se abrió desde una, ruta absoluta de la
    // sección en caso contrario (Canales por defecto). El canal se
    // conserva en el coordinador (pauta 14) para reanudarlo en una
    // vista con reproductor, pero esta página ya no reanuda sola si
    // vuelve a aparecer (ExitFullscreen).
    private async Task ExitPlayerAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        PlayerElement.Stop();
        _viewModel.ExitFullscreen();
        RestoreChromeAndOrientation();
        Shell? shell = Shell.Current;
        if (shell is null)
        {
            _exiting = false;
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

#if ANDROID
    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Could not hook the player fullscreen button; the system back button remains the way out of the player.")]
    private partial void LogFullscreenHookFailed();
#endif
}
