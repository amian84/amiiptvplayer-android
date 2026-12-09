using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Views;

public partial class FavouritesPage : ContentPage
{
    private readonly ChannelsViewModel _viewModel;

    public FavouritesPage(ChannelsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.FilterKind = null;
        _viewModel.ShowFavouritesOnly = true;
        _ = _viewModel.InitializeAsync();
    }
}
