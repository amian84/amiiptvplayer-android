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
        // La guía se reconstruye cada vez que se entra en la página, para
        // que un refresco de la EPG en Ajustes se vea al volver aquí.
        _viewModel.IsBusy = true;
        _ = SafeFireAndForget.RunAsync(_viewModel.ReloadAsync(), _logger);
    }
}
