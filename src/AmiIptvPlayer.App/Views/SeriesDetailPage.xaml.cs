using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Views;

// Detalle de una serie: la clave llega por la ruta ("series") y el
// ViewModel busca el grupo ya construido por ChannelsViewModel.
[QueryProperty(nameof(SeriesKey), "series")]
public sealed partial class SeriesDetailPage : ContentPage
{
    private readonly SeriesDetailViewModel _viewModel;
    private string? _seriesKey;

    public SeriesDetailPage(SeriesDetailViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    public string? SeriesKey
    {
        get => _seriesKey;
        set
        {
            _seriesKey = value;
            _viewModel.LoadSeries(value);
        }
    }
}
