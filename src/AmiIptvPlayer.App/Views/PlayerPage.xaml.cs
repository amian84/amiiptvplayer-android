using AmiIptvPlayer.App.ViewModels;

#if ANDROID
using AmiIptvPlayer.App.Platforms.Android;
#endif

namespace AmiIptvPlayer.App.Views;

public sealed partial class PlayerPage : ContentPage
{
    public PlayerPage(PlayerViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
#if ANDROID
        if (Platform.CurrentActivity is MainActivity activity)
        {
            activity.SetPlayerFullscreen(true);
        }
#endif
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        PlayerElement.Pause();
#if ANDROID
        if (Platform.CurrentActivity is MainActivity activity)
        {
            activity.SetPlayerFullscreen(false);
        }
#endif
    }
}
