using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.Views;

public partial class MoviesPage : ContentPage
{
    private readonly ChannelsViewModel _viewModel;

    public MoviesPage(ChannelsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.ShowFavouritesOnly = false;
        _viewModel.FilterKind = ContentKind.Movie;
        _ = _viewModel.InitializeAsync();
    }
}
