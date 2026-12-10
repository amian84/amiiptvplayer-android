using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using CommunityToolkit.Maui.Core;
using Microsoft.Extensions.Logging;

#if ANDROID
using AmiIptvPlayer.App.Platforms.Android;
using AndroidX.Media3.UI;
#endif

namespace AmiIptvPlayer.App.Views;

public sealed partial class PlayerPage : ContentPage
{
    private readonly PlayerViewModel _viewModel;
    private readonly ILogger<PlayerPage> _logger;
    private string? _originRoute;
    private bool _exiting;

#if ANDROID
    // PlayerView de ExoPlayer dentro del MediaElement, para enganchar su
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
    }

    // El stream no se pudo cargar o decodificar: el ViewModel muestra el
    // mensaje en la página y apaga el spinner.
    private void OnMediaFailed(object? sender, MediaFailedEventArgs e) =>
        _viewModel.ReportPlaybackFailure(e.ErrorMessage);

    // El stream abrió: se apaga el spinner y se limpia cualquier error
    // anterior.
    private void OnMediaOpened(object? sender, EventArgs e) => _viewModel.ReportPlaybackOpened();

    protected override void OnAppearing()
    {
        base.OnAppearing();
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
        if (_viewModel.ResumeFullscreen())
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
        // Al salir del reproductor se para de verdad (pauta 45): Stop
        // del elemento nativo y StopAll del coordinador, que además vacía
        // la fuente del ViewModel. Solo pausar conservaba la fuente y un
        // cambio posterior de fuente podía reactivar el MediaElement de
        // una página ya sacada de la pila, dejando el audio sonando al
        // volver a Guía o al ir a Inicio. El canal se conserva en el
        // coordinador para reanudarlo al volver a una vista con
        // reproductor, y el error se limpia para no dejarlo pegado
        // (pauta 37).
        PlayerElement.Stop();
        _viewModel.StopFullscreen();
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
    // Botón de pantalla completa de los controles del propio MediaElement:
    // el toolkit lo gestiona en privado (MauiMediaElement, sin evento
    // público) y solo reparenta la vista del reproductor dentro de la
    // ventana; en esta app, que ya es a pantalla completa, salir con ese
    // botón no cambiaba nada visible y el usuario seguía en el
    // reproductor (pauta 27). Se engancha el evento público del
    // PlayerView de ExoPlayer que el toolkit también escucha
    // (PlayerView.FullscreenButtonClick, con isFullscreen en P0): al
    // salir (false) se cierra la página como con el botón atrás; al
    // entrar (true) no se hace nada, la página ya es a pantalla completa.
    // La vista se busca en la jerarquía del MediaElement
    // (CoordinatorLayout > RelativeLayout > PlayerView en
    // CommunityToolkit.Maui.MediaElement 10.0.0); si no se encuentra, se
    // registra y la salida sigue siendo el atrás del sistema.
    private void HookFullscreenButton()
    {
        if (_fullscreenHooked)
        {
            return;
        }

        if (PlayerElement.Handler?.PlatformView is not Android.Views.ViewGroup root
            || FindPlayerView(root) is not { } playerView)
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

    private static PlayerView? FindPlayerView(Android.Views.ViewGroup root)
    {
        for (int i = 0; i < root.ChildCount; i++)
        {
            Android.Views.View? child = root.GetChildAt(i);
            if (child is PlayerView playerView)
            {
                return playerView;
            }

            if (child is Android.Views.ViewGroup group && FindPlayerView(group) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void OnPlayerFullscreenButtonClick(object? sender, PlayerView.FullscreenButtonClickEventArgs e)
    {
        if (!e.P0)
        {
            _ = SafeFireAndForget.RunAsync(ExitPlayerAsync(), _logger);
        }
    }
#endif

    // Salida del reproductor: navegación absoluta a la sección de origen
    // guardada al abrir (Canales por defecto). No se usa GoToAsync(".."):
    // el Pop solo saca una página, así que con dos PlayerPage apiladas
    // (o cualquier página intermedia) el usuario seguiría dentro de un
    // reproductor; la ruta absoluta aterriza seguro en la sección de
    // origen y cierra el reproductor. La pausa y la restauración de
    // orientación/barras las hace OnDisappearing al salir de la página;
    // el canal se conserva en el coordinador (pauta 14) y al volver a
    // una vista con reproductor se reanuda.
    private async Task ExitPlayerAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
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
    private static string? OriginRouteFromStack()
    {
        if (Shell.Current?.Navigation.NavigationStack is not { Count: >= 2 } stack)
        {
            return null;
        }

        return PlayerViewModel.RouteForOriginPage(stack[^2].GetType().Name);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to exit the fullscreen player.")]
    private partial void LogExitPlayerFailed(Exception exception);

#if ANDROID
    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Could not hook the player fullscreen button; the system back button remains the way out of the player.")]
    private partial void LogFullscreenHookFailed();
#endif
}
