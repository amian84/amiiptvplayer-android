using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class ChannelsPage : ContentPage
{
    private readonly ChannelsViewModel _viewModel;
    private readonly ILogger<ChannelsPage> _logger;

    public ChannelsPage(ChannelsViewModel viewModel, ILogger<ChannelsPage> logger)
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
        _ = SafeFireAndForget.RunAsync(_viewModel.EnterChannelsTabAsync(), _logger);
    }
}
