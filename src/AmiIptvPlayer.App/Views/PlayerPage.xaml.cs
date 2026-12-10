using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

#if ANDROID
using AmiIptvPlayer.App.Platforms.Android;
#endif

namespace AmiIptvPlayer.App.Views;

public sealed partial class PlayerPage : ContentPage
{
    private readonly PlayerViewModel _viewModel;
    private readonly ILogger<PlayerPage> _logger;
    private string? _originRoute;
    private bool _exiting;

    public PlayerPage(PlayerViewModel viewModel, ILogger<PlayerPage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // La sección desde la que se abrió el reproductor (la página
        // debajo de esta en la pila de navegación): si el Pop falla, la
        // salida navega a ella. Solo se guarda la primera vez.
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
        if (_viewModel.ResumeFullscreen())
        {
            PlayerElement.Play();
        }
    }

    // Botón atrás de Android y gesto atrás: cierran el reproductor y
    // vuelven a la sección desde la que se abrió (Canales, Inicio,
    // Guía...). Shell delega el atrás en esta página cuando lo
    // sobrescribe; al devolver true el Pop lo hace ExitPlayerAsync para
    // poder usar la ruta de origen guardada como respaldo.
    protected override bool OnBackButtonPressed()
    {
        _ = SafeFireAndForget.RunAsync(ExitPlayerAsync(), _logger);
        return true;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        PlayerElement.Pause();
        _viewModel.PauseFullscreen();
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

    // Salida del reproductor: Pop a la sección anterior de la pila de
    // Shell; si no hay página a la que volver, navegación a la ruta de
    // origen guardada al abrir (Canales por defecto). La pausa y la
    // restauración de orientación/barras las hace OnDisappearing al salir
    // de la página; el canal se conserva en el coordinador (pauta 14) y
    // al volver a una vista con reproductor se reanuda.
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
            if (shell.Navigation.NavigationStack.Count > 1)
            {
                await shell.GoToAsync("..");
                return;
            }

            await shell.GoToAsync(_originRoute ?? "//ChannelsPage");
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

        return RouteForOrigin(stack[^2]);
    }

    private static string? RouteForOrigin(Page origin) => origin switch
    {
        HomePage => "//HomePage",
        ChannelsPage => "//ChannelsPage",
        FavouritesPage => "//FavouritesPage",
        MoviesPage => "//MoviesPage",
        SeriesPage => "//SeriesPage",
        GuidePage => "//GuidePage",
        SettingsPage => "//SettingsPage",
        _ => null,
    };

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to exit the fullscreen player.")]
    private partial void LogExitPlayerFailed(Exception exception);
}
