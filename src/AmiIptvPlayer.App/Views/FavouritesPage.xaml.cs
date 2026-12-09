using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class FavouritesPage : ContentPage
{
    private readonly ChannelsViewModel _viewModel;
    private readonly ILogger<FavouritesPage> _logger;

    public FavouritesPage(ChannelsViewModel viewModel, ILogger<FavouritesPage> logger)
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
        _ = SafeFireAndForget.RunAsync(_viewModel.EnterFavouritesTabAsync(), _logger);
    }
}
