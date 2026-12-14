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
        // Spinner visible desde el primer frame al cambiar de
        // sección: se activa aquí, en el hilo de UI y antes de
        // lanzar la carga (como Cine/Series, pautas 30/31); el
        // EnterTab lo baja al terminar. Sin esto, el overlay solo
        // aparecía cuando la carga ya había cedido el hilo y en
        // cambios rápidos no llegaba a pintarse.
        _viewModel.IsBusy = true;
        _ = SafeFireAndForget.RunAsync(_viewModel.EnterFavouritesTabAsync(), _logger);
    }
}
