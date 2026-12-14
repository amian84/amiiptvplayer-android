using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class MoviesAllPage : ContentPage
{
    private readonly MoviesAllViewModel _viewModel;
    private readonly ILogger<MoviesAllPage> _logger;

    public MoviesAllPage(MoviesAllViewModel viewModel, ILogger<MoviesAllPage> logger)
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
        _viewModel.IsBusy = true;
        _ = SafeFireAndForget.RunAsync(_viewModel.EnterAsync(), _logger);
    }
}
