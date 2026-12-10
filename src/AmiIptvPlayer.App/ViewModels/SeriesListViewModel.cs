using System.Collections.ObjectModel;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Domain.Channels;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// Lista de Series con slide de grupos y búsqueda (pauta 32). SeriesPage
// usa ChannelsViewModel como BindingContext compartido con otras
// páginas, y ese archivo no se toca: este ViewModel lo envuelve en
// solo lectura (SeriesGroups ya construidos, EnterSeriesTabAsync para
// cargar) y añade encima el filtrado por grupo y por texto, igual que
// en películas y canales. La selección de una serie se reenvía al
// ChannelsViewModel, que es quien navega a su detalle.
public sealed partial class SeriesListViewModel : ObservableObject
{
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly ILogger<SeriesListViewModel> _logger;

    public SeriesListViewModel(ChannelsViewModel channelsViewModel, ILogger<SeriesListViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        _channelsViewModel = channelsViewModel;
        _logger = logger;
    }

    // Series filtradas (grupo + búsqueda), ordenadas alfabéticamente.
    public ObservableCollection<SeriesGroup> FilteredSeriesGroups { get; } = [];

    // Grupos M3U con al menos una serie, con "Todos" primero.
    public ObservableCollection<string> SeriesGroupNames { get; } = [];

    [ObservableProperty]
    private string _selectedSeriesGroupName = ChannelsViewModel.AllGroupsLabel;

    // Búsqueda solo dentro de las series; si hay un grupo marcado, la
    // búsqueda es dentro de ese grupo.
    [ObservableProperty]
    private string _searchText = string.Empty;

    // Serie tocada en la lista: se reenvía al ChannelsViewModel, que
    // navega a su detalle. Se resetea al navegar, como
    // SelectedSeriesGroup en ChannelsViewModel.
    [ObservableProperty]
    private SeriesGroup? _selectedSeriesGroup;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    public bool HasNoSeriesGroups => FilteredSeriesGroups.Count == 0;

    // Prepara la vista al aparecer: el spinner se activa y se cede una
    // vez para que se pinte aunque la lista ya esté cacheada; al
    // terminar se baja siempre. Sin Task.Delay: solo la carga real y
    // una cesión.
    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await Task.Yield();
            await _channelsViewModel.EnterSeriesTabAsync(cancellationToken);
            RebuildSeriesGroupNames();
            ApplyFilter();
            ErrorMessage = _channelsViewModel.ErrorMessage;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The series could not be loaded.";
            LogLoadFailed(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Grupos M3U de los episodios de cada serie, en orden de aparición.
    // SeriesGroup no guarda el grupo M3U: se deriva de sus episodios.
    public static IReadOnlyList<string> GroupNamesOf(SeriesGroup series)
    {
        ArgumentNullException.ThrowIfNull(series);
        return series.Seasons
            .SelectMany(season => season.Episodes)
            .Select(episode => episode.Group)
            .OfType<string>()
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private void RebuildSeriesGroupNames()
    {
        SeriesGroupNames.Clear();
        SeriesGroupNames.Add(ChannelsViewModel.AllGroupsLabel);
        foreach (SeriesGroup series in _channelsViewModel.SeriesGroups)
        {
            foreach (string group in GroupNamesOf(series))
            {
                // Con el filtro de adultos activado, los grupos de
                // adultos no aparecen en el slide (pauta 40).
                if (_channelsViewModel.HideAdultContent && AdultContentFilter.IsAdultGroup(group))
                {
                    continue;
                }

                if (!SeriesGroupNames.Contains(group))
                {
                    SeriesGroupNames.Add(group);
                }
            }
        }

        if (!SeriesGroupNames.Contains(SelectedSeriesGroupName))
        {
            SelectedSeriesGroupName = ChannelsViewModel.AllGroupsLabel;
        }
    }

    // Reaplica el filtro con spinner: se activa y se cede una vez para
    // que se pinte antes del trabajo pesado, también al cambiar de
    // grupo o de búsqueda (pauta 31). Público para que los tests
    // puedan esperar a que termine el filtrado lanzado desde los
    // cambios de propiedad.
    public async Task ApplyFilterAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            ApplyFilter();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyFilter()
    {
        string? group = SelectedSeriesGroupName == ChannelsViewModel.AllGroupsLabel
            ? null
            : SelectedSeriesGroupName;
        IEnumerable<SeriesGroup> query = _channelsViewModel.SeriesGroups;
        if (group is not null)
        {
            query = query.Where(series => GroupNamesOf(series).Contains(group, StringComparer.Ordinal));
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            query = query.Where(series => series.Title.Contains(SearchText, StringComparison.OrdinalIgnoreCase));
        }

        // Con el filtro de adultos activado, las series cuyos grupos
        // son todos de adultos no aparecen en la lista (pauta 40); una
        // serie con episodios también en grupos no adultos se conserva.
        if (_channelsViewModel.HideAdultContent)
        {
            query = query.Where(series => GroupNamesOf(series).Any(group => !AdultContentFilter.IsAdultGroup(group)));
        }

        var filtered = query.OrderBy(series => series.Title, TitleSorting.Comparer).ToList();
        FilteredSeriesGroups.Clear();
        foreach (SeriesGroup series in filtered)
        {
            FilteredSeriesGroups.Add(series);
        }

        OnPropertyChanged(nameof(HasNoSeriesGroups));
    }

    partial void OnSelectedSeriesGroupNameChanged(string value) =>
        _ = SafeFireAndForget.RunAsync(ApplyFilterAsync(), _logger);

    partial void OnSearchTextChanged(string value) =>
        _ = SafeFireAndForget.RunAsync(ApplyFilterAsync(), _logger);

    partial void OnSelectedSeriesGroupChanged(SeriesGroup? value)
    {
        if (value is null)
        {
            return;
        }

        _channelsViewModel.SelectedSeriesGroup = value;
        SelectedSeriesGroup = null;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the series list.")]
    private partial void LogLoadFailed(Exception exception);
}
