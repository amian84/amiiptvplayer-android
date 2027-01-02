using System.Collections.ObjectModel;
using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// Lista de Series con slide de grupos y búsqueda: las series las
// agrupa y ordena AmiIptvParser (QuerySeries) y solo se traen las de
// la ventana visible más la siguiente (pauta 70: 20 + 20 al entrar,
// 40 más al hacer scroll), sin construir la lista entera de series de
// una lista enorme. La selección de una serie se reenvía al
// ChannelsViewModel, que es quien navega a su detalle.
public sealed partial class SeriesListViewModel : ObservableObject
{
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly ILogger<SeriesListViewModel> _logger;

    // Refiltro asíncrono (pauta 59): secuencia, tarea pendiente y
    // contador del spinner; solo aplica el último cambio.
    private int _filterSequence;
    private readonly List<Task> _pendingFilterTasks = [];
    private int _busyCount;
    private int _totalSeries;
    private bool _loadingMore;
    private bool _suppressGroupRefilter;

    public SeriesListViewModel(ChannelsViewModel channelsViewModel, ILogger<SeriesListViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        _channelsViewModel = channelsViewModel;
        _logger = logger;
    }

    // Series de la ventana cargada (grupo + búsqueda), ordenadas
    // alfabéticamente por la librería.
    public ObservableCollection<SeriesItem> FilteredSeriesGroups { get; } = [];

    // Grupos con al menos una serie, con "Todos" primero.
    public ObservableCollection<string> SeriesGroupNames { get; } = [];

    [ObservableProperty]
    private string _selectedSeriesGroupName = ChannelsViewModel.AllGroupsLabel;

    // Búsqueda solo dentro de las series; si hay un grupo marcado, la
    // búsqueda es dentro de ese grupo.
    [ObservableProperty]
    private string _searchText = string.Empty;

    // Serie tocada en la lista: se reenvía al ChannelsViewModel, que
    // navega a su detalle.
    [ObservableProperty]
    private SeriesItem? _selectedSeriesGroup;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    public bool HasNoSeriesGroups => FilteredSeriesGroups.Count == 0;

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        BeginBusy();
        ErrorMessage = null;
        try
        {
            await ChannelsViewModel.YieldForSpinnerAsync();
            await _channelsViewModel.EnterSeriesTabAsync(cancellationToken);
            // El índice de series se construye al pedir los grupos:
            // fuera del hilo de UI, con el spinner ya pintado.
            List<string> groupNames = await Task.Run(() => _channelsViewModel.SeriesGroupNames().ToList());
            RebuildSeriesGroupNames(groupNames);
            await ApplyFilterAsync(cancellationToken);
            ErrorMessage = _channelsViewModel.ErrorMessage;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudieron cargar las series.";
            LogLoadFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    private void RebuildSeriesGroupNames(List<string> groupNames)
    {
        SeriesGroupNames.Clear();
        SeriesGroupNames.Add(ChannelsViewModel.AllGroupsLabel);
        foreach (string group in groupNames)
        {
            SeriesGroupNames.Add(group);
        }

        if (!SeriesGroupNames.Contains(SelectedSeriesGroupName))
        {
            // EnterAsync refiltra justo después: sin suprimir, el
            // cambio de grupo lanzaría un segundo refiltro en carrera.
            _suppressGroupRefilter = true;
            try
            {
                SelectedSeriesGroupName = ChannelsViewModel.AllGroupsLabel;
            }
            finally
            {
                _suppressGroupRefilter = false;
            }
        }
    }

    // Primera ventana del filtro (grupo + búsqueda) con spinner; solo
    // aplica el último cambio lanzado.
    public Task ApplyFilterAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = new SeriesFilterSnapshot(SelectedSeriesGroupName, SearchText, _channelsViewModel.CatalogueGeneration);
        int sequence = ++_filterSequence;
        BeginBusy();
        Task task = ApplyFilterCoreAsync(sequence, snapshot);
        _pendingFilterTasks.Add(task);
        return task;
    }

    // Espera a TODOS los refiltros lanzados, no solo al último:
    // los descartados por secuencia también cuentan en el
    // contador del spinner hasta que terminan, y esperar solo
    // el último dejaba IsBusy a true al comprobar (flake del
    // CI #20, reproducido en local).
    public async Task WhenSeriesFilterAppliedAsync()
    {
        while (true)
        {
            Task[] pending = [.. _pendingFilterTasks.Where(task => !task.IsCompleted)];
            if (pending.Length == 0)
            {
                break;
            }

            await Task.WhenAll(pending);
        }

        _pendingFilterTasks.RemoveAll(task => task.IsCompleted);
    }

    private async Task ApplyFilterCoreAsync(int sequence, SeriesFilterSnapshot snapshot)
    {
        try
        {
            await ChannelsViewModel.YieldForSpinnerAsync();
            (IReadOnlyList<SeriesItem> items, int total) = await Task.Run(
                () => _channelsViewModel.QuerySeriesWindow(
                    snapshot.SelectedGroupName,
                    snapshot.SearchText,
                    skip: 0,
                    take: ChannelsViewModel.WindowSize));
            if (sequence != _filterSequence)
            {
                return;
            }

            _totalSeries = total;
            FilteredSeriesGroups.Clear();
            foreach (SeriesItem series in items)
            {
                FilteredSeriesGroups.Add(series);
            }

            OnPropertyChanged(nameof(HasNoSeriesGroups));
            ErrorMessage = null;
        }
        finally
        {
            EndBusy();
        }
    }

    // Siguiente ventana de series al hacer scroll (pauta 70).
    [RelayCommand]
    private async Task LoadMoreSeriesAsync()
    {
        if (_loadingMore || FilteredSeriesGroups.Count >= _totalSeries)
        {
            return;
        }

        var snapshot = new SeriesFilterSnapshot(SelectedSeriesGroupName, SearchText, _channelsViewModel.CatalogueGeneration);
        int skip = FilteredSeriesGroups.Count;
        _loadingMore = true;
        try
        {
            (IReadOnlyList<SeriesItem> items, int total) = await Task.Run(
                () => _channelsViewModel.QuerySeriesWindow(
                    snapshot.SelectedGroupName,
                    snapshot.SearchText,
                    skip,
                    ChannelsViewModel.WindowSize));
            if (snapshot.SelectedGroupName != SelectedSeriesGroupName
                || snapshot.SearchText != SearchText
                || skip != FilteredSeriesGroups.Count)
            {
                return;
            }

            if (snapshot.CatalogueGeneration != _channelsViewModel.CatalogueGeneration)
            {
                // El catálogo cambió: esta ventana es de otro. Se
                // reconstruye la primera para no atascar el scroll.
                _loadingMore = false;
                await ApplyFilterAsync();
                return;
            }

            _totalSeries = total;
            foreach (SeriesItem series in items)
            {
                FilteredSeriesGroups.Add(series);
            }

            OnPropertyChanged(nameof(HasNoSeriesGroups));
        }
        finally
        {
            _loadingMore = false;
        }
    }

    private sealed record SeriesFilterSnapshot(string SelectedGroupName, string SearchText, int CatalogueGeneration);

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

    partial void OnSelectedSeriesGroupNameChanged(string value)
    {
        if (_suppressGroupRefilter)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(ApplyFilterAsync(), _logger);
    }

    partial void OnSearchTextChanged(string value) =>
        _ = SafeFireAndForget.RunAsync(ApplyFilterAsync(), _logger);

    partial void OnSelectedSeriesGroupChanged(SeriesItem? value)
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
