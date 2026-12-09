using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class GuidePage : ContentPage
{
    private readonly GuideViewModel _viewModel;
    private readonly ILogger<GuidePage> _logger;

    public GuidePage(GuideViewModel viewModel, ILogger<GuidePage> logger)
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
        _ = SafeFireAndForget.RunAsync(_viewModel.InitializeAsync(), _logger);
    }
}
