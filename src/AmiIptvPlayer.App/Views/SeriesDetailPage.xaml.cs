using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

// Detalle de una serie: la clave llega por la ruta ("series") y el
// ViewModel busca el grupo ya construido por ChannelsViewModel.
[QueryProperty(nameof(SeriesKey), "series")]
public sealed partial class SeriesDetailPage : ContentPage
{
    private readonly SeriesDetailViewModel _viewModel;
    private readonly ILogger<SeriesDetailPage> _logger;
    private string? _seriesKey;

    public SeriesDetailPage(SeriesDetailViewModel viewModel, ILogger<SeriesDetailPage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        BindingContext = viewModel;
    }

    public string? SeriesKey
    {
        get => _seriesKey;
        set
        {
            _seriesKey = value;
            _ = SafeFireAndForget.RunAsync(_viewModel.LoadSeriesAsync(value), _logger);
        }
    }
}
