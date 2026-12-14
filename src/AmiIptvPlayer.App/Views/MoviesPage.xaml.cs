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

        // Pauta 30: al volver atrás desde «Ver todo» la reconstrucción
        // de la sección tarda un poco; el spinner se activa aquí mismo,
        // en el hilo de UI y antes de lanzar la carga, para que se
        // pinte aunque la vista ya esté cacheada. EnterMoviesTabAsync
        // también lo activa y lo baja al terminar.
        _viewModel.IsBusy = true;
        _ = SafeFireAndForget.RunAsync(_viewModel.EnterMoviesTabAsync(), _logger);
    }
}
