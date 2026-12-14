using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

// Ficha de una película: la clave llega por la ruta ("movie", la URL de
// stream) y el ViewModel busca la película en la lista cargada.
[QueryProperty(nameof(MovieKey), "movie")]
public sealed partial class MovieDetailPage : ContentPage
{
    private readonly MovieDetailViewModel _viewModel;
    private readonly ILogger<MovieDetailPage> _logger;
    private string? _movieKey;

    public MovieDetailPage(MovieDetailViewModel viewModel, ILogger<MovieDetailPage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        BindingContext = viewModel;
    }

    public string? MovieKey
    {
        get => _movieKey;
        set
        {
            _movieKey = value;
            _ = SafeFireAndForget.RunAsync(_viewModel.LoadMovieAsync(value), _logger);
        }
    }
}
