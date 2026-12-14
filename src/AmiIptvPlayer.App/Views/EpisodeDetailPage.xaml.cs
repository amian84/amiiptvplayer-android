using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

// Ficha de un episodio: la clave llega por la ruta ("episode", la URL
// de stream) y el ViewModel busca el episodio en la lista cargada.
[QueryProperty(nameof(EpisodeKey), "episode")]
public sealed partial class EpisodeDetailPage : ContentPage
{
    private readonly EpisodeDetailViewModel _viewModel;
    private readonly ILogger<EpisodeDetailPage> _logger;
    private string? _episodeKey;

    public EpisodeDetailPage(EpisodeDetailViewModel viewModel, ILogger<EpisodeDetailPage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        BindingContext = viewModel;
    }

    public string? EpisodeKey
    {
        get => _episodeKey;
        set
        {
            _episodeKey = value;
            _ = SafeFireAndForget.RunAsync(_viewModel.LoadEpisodeAsync(value), _logger);
        }
    }
}
