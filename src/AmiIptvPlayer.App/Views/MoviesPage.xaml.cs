using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class MoviesPage : ContentPage
{
    private readonly ChannelsViewModel _viewModel;
    private readonly ILogger<MoviesPage> _logger;

    public MoviesPage(ChannelsViewModel viewModel, ILogger<MoviesPage> logger)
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
        _ = SafeFireAndForget.RunAsync(_viewModel.EnterMoviesTabAsync(), _logger);
    }
}
