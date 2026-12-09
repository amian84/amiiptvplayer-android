using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class SeriesPage : ContentPage
{
    private readonly ChannelsViewModel _viewModel;
    private readonly ILogger<SeriesPage> _logger;

    public SeriesPage(ChannelsViewModel viewModel, ILogger<SeriesPage> logger)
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
        _ = SafeFireAndForget.RunAsync(_viewModel.EnterSeriesTabAsync(), _logger);
    }
}
