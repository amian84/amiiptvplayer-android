using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class SeriesPage : ContentPage
{
    private readonly SeriesListViewModel _viewModel;
    private readonly ILogger<SeriesPage> _logger;

    public SeriesPage(SeriesListViewModel viewModel, ILogger<SeriesPage> logger)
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

        // Pauta 31: el spinner se activa al entrar (también al volver
        // atrás), antes de lanzar la carga, para que se pinte aunque
        // la vista ya esté cacheada. EnterAsync lo baja al terminar.
        _viewModel.IsBusy = true;
        _ = SafeFireAndForget.RunAsync(_viewModel.EnterAsync(), _logger);
    }
}
