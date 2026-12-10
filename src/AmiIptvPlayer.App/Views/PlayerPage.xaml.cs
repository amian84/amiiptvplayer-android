using AmiIptvPlayer.App.ViewModels;

#if ANDROID
using AmiIptvPlayer.App.Platforms.Android;
#endif

namespace AmiIptvPlayer.App.Views;

public sealed partial class PlayerPage : ContentPage
{
    private readonly PlayerViewModel _viewModel;

    public PlayerPage(PlayerViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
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
}
