using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Views;

public sealed partial class PlayerPage : ContentPage
{
    public PlayerPage(PlayerViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        PlayerElement.Pause();
    }
}
