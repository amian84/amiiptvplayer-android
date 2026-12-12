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

    // Refiltro asíncrono (pauta 59): secuencia, tarea pendiente y
    // contador del spinner, igual que en ChannelsViewModel y
    // MoviesAllViewModel. Sin secuencia, dos refiltros concurrentes
    // (cambio de grupo/búsqueda y otro justo después) aplicaban su
    // resultado en cualquier orden mutando FilteredSeriesGroups a la
    // vez.
    private int _filterSequence;
    private Task _pendingFilterTask = Task.CompletedTask;
    private int _busyCount;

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
        BeginBusy();
        ErrorMessage = null;
        try
        {
            await Task.Yield();
            await _channelsViewModel.EnterSeriesTabAsync(cancellationToken);
            RebuildSeriesGroupNames();
            await ApplyFilterAsync(cancellationToken);
            ErrorMessage = _channelsViewModel.ErrorMessage;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The series could not be loaded.";
            LogLoadFailed(ex);
        }
        finally
        {
            EndBusy();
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

    // Reaplica el filtro con spinner: se activa en el acto y el
    // cálculo corre fuera del hilo de UI (pauta 59). Público para que
    // los tests puedan esperar a que termine el filtrado lanzado desde
    // los cambios de propiedad; también está
    // WhenSeriesFilterAppliedAsync para esperar el último lanzado sin
    // lanzar otro. Cada llamada captura grupo/búsqueda en el momento
    // del cambio y lleva su secuencia: solo aplica el último.
    public Task ApplyFilterAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = new SeriesFilterSnapshot(
            _channelsViewModel.SeriesGroups.ToList(),
            SelectedSeriesGroupName,
            SearchText,
            _channelsViewModel.HideAdultContent);
        int sequence = ++_filterSequence;
        BeginBusy();
        Task task = ApplyFilterCoreAsync(sequence, snapshot);
        _pendingFilterTask = task;
        return task;
    }

    // Espera a que el último refiltro lanzado haya aplicado su
    // resultado, igual que WhenFilterAppliedAsync en ChannelsViewModel.
    public async Task WhenSeriesFilterAppliedAsync()
    {
        Task pending;
        do
        {
            pending = _pendingFilterTask;
            await pending;
        }
        while (!ReferenceEquals(pending, _pendingFilterTask));
    }

    // Pauta 59: el filtrado/ordenación corre fuera del hilo de UI
    // (Task.Run solo para el cálculo CPU puro, sobre una copia) y el
    // resultado se aplica a la colección observable al volver; antes
    // bloqueaba el hilo tras el Yield y el spinner quedaba congelado.
    private async Task ApplyFilterCoreAsync(int sequence, SeriesFilterSnapshot snapshot)
    {
        try
        {
            await Task.Yield();
            List<SeriesGroup> filtered = await Task.Run(
                () => FilterSeries(snapshot.AllSeries, snapshot.SelectedGroupName, snapshot.SearchText, snapshot.HideAdultContent));
            if (sequence != _filterSequence)
            {
                return;
            }

            FilteredSeriesGroups.Clear();
            foreach (SeriesGroup series in filtered)
            {
                FilteredSeriesGroups.Add(series);
            }

            OnPropertyChanged(nameof(HasNoSeriesGroups));
        }
        finally
        {
            EndBusy();
        }
    }

    private sealed record SeriesFilterSnapshot(
        List<SeriesGroup> AllSeries,
        string SelectedGroupName,
        string SearchText,
        bool HideAdultContent);

    // Spinner con contador, como en ChannelsViewModel.
    private void BeginBusy()
    {
        _busyCount++;
        IsBusy = true;
    }

    private void EndBusy()
    {
        _busyCount = Math.Max(0, _busyCount - 1);
        IsBusy = _busyCount > 0;
    }

    private static List<SeriesGroup> FilterSeries(
        List<SeriesGroup> allSeries,
        string selectedGroupName,
        string searchText,
        bool hideAdultContent)
    {
        string? group = selectedGroupName == ChannelsViewModel.AllGroupsLabel
            ? null
            : selectedGroupName;
        IEnumerable<SeriesGroup> query = allSeries;
        if (group is not null)
        {
            query = query.Where(series => GroupNamesOf(series).Contains(group, StringComparer.Ordinal));
        }

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            query = query.Where(series => series.Title.Contains(searchText, StringComparison.OrdinalIgnoreCase));
        }

        // Con el filtro de adultos activado, las series cuyos grupos
        // son todos de adultos no aparecen en la lista (pauta 40); una
        // serie con episodios también en grupos no adultos se conserva.
        if (hideAdultContent)
        {
            query = query.Where(series => GroupNamesOf(series).Any(group => !AdultContentFilter.IsAdultGroup(group)));
        }

        return query.OrderBy(series => series.Title, TitleSorting.Comparer).ToList();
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
