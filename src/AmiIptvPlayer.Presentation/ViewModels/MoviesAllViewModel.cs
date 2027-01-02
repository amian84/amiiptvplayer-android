using System.Collections.ObjectModel;
using AmiIptvPlayer.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// «Ver todo» de Cine: todas las películas en lista para ir bajando,
// con slide de grupos arriba ("Todos" primero), lupa para buscar solo
// dentro de las películas (dentro del grupo marcado, si hay uno) y
// ventana dinámica (pauta 70: 20 + 20 al entrar, 40 más al hacer
// scroll) consultada al catálogo de AmiIptvParser, ordenada
// alfabéticamente. Solo existen los items de las ventanas pedidas. Al
// tocar una película se abre su ficha (MovieDetailPage).
public sealed partial class MoviesAllViewModel : ObservableObject
{
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly ILogger<MoviesAllViewModel> _logger;
    private int _totalMovies;
    private bool _loadingMore;

    // Refiltro asíncrono (pauta 59): secuencia, tarea pendiente y
    // contador del spinner; solo aplica el último cambio.
    private int _filterSequence;
    private readonly List<Task> _pendingFilterTasks = [];
    private int _busyCount;
    private bool _suppressGroupRefilter;
    private bool _navigatingToDetail;

    private readonly INavigationService _navigation;

    public MoviesAllViewModel(ChannelsViewModel channelsViewModel, ILogger<MoviesAllViewModel> logger, INavigationService? navigation = null)
    {
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        _channelsViewModel = channelsViewModel;
        _navigation = navigation ?? NullNavigationService.Instance;
        _logger = logger;
    }

    public ObservableCollection<ChannelItemViewModel> VisibleMovies { get; } = [];

    // Grupos con películas, con "Todos" primero, en el orden de la lista.
    public ObservableCollection<string> MovieGroupNames { get; } = [];

    [ObservableProperty]
    private string _selectedMovieGroupName = ChannelsViewModel.AllGroupsLabel;

    [ObservableProperty]
    private string _searchText = string.Empty;

    // Película tocada en la lista: abre su ficha.
    [ObservableProperty]
    private ChannelItemViewModel? _selectedMovie;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasNoMovies;

    [ObservableProperty]
    private string? _errorMessage;

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        BeginBusy();
        ErrorMessage = null;
        try
        {
            await ChannelsViewModel.YieldForSpinnerAsync();
            await _channelsViewModel.InitializeAsync(cancellationToken);
            await _channelsViewModel.EnsureDisplaySettingsAsync(cancellationToken);
            RebuildMovieGroups();
            await ApplyMovieFilterAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudieron cargar las películas.";
            LogLoadFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    // Siguiente ventana de películas al hacer scroll (pauta 70).
    [RelayCommand]
    private async Task LoadMoreMoviesAsync()
    {
        if (_loadingMore || VisibleMovies.Count >= _totalMovies)
        {
            return;
        }

        var snapshot = new MovieFilterSnapshot(SelectedMovieGroupName, SearchText, _channelsViewModel.CatalogueGeneration);
        int skip = VisibleMovies.Count;
        _loadingMore = true;
        try
        {
            (IReadOnlyList<ChannelItemViewModel> items, int total) = await Task.Run(
                () => _channelsViewModel.QueryMoviesWindow(
                    snapshot.Group,
                    snapshot.SearchText,
                    skip,
                    ChannelsViewModel.WindowSize));
            if (snapshot.Group != SelectedMovieGroupName
                || snapshot.SearchText != SearchText
                || skip != VisibleMovies.Count)
            {
                return;
            }

            if (snapshot.CatalogueGeneration != _channelsViewModel.CatalogueGeneration)
            {
                // El catálogo cambió: esta ventana es de otro. Se
                // reconstruye la primera para no atascar el scroll.
                _loadingMore = false;
                await ApplyMovieFilterAsync();
                return;
            }

            _totalMovies = total;
            foreach (ChannelItemViewModel item in items)
            {
                // Creado en segundo plano: favorito y EPG pueden haber
                // cambiado mientras se consultaba la ventana.
                _channelsViewModel.RefreshCreatedItemState(item);
                VisibleMovies.Add(item);
            }
        }
        finally
        {
            _loadingMore = false;
        }
    }

    private void RebuildMovieGroups()
    {
        MovieGroupNames.Clear();
        MovieGroupNames.Add(ChannelsViewModel.AllGroupsLabel);
        foreach (string group in _channelsViewModel.MovieGroupNames())
        {
            MovieGroupNames.Add(group);
        }

        if (!MovieGroupNames.Contains(SelectedMovieGroupName))
        {
            // EnterAsync refiltra justo después: sin suprimir, el
            // cambio de grupo lanzaría un segundo refiltro en carrera.
            _suppressGroupRefilter = true;
            try
            {
                SelectedMovieGroupName = ChannelsViewModel.AllGroupsLabel;
            }
            finally
            {
                _suppressGroupRefilter = false;
            }
        }
    }

    // Primera ventana del filtro (grupo + búsqueda) con spinner; solo
    // aplica el último cambio lanzado.
    public Task ApplyMovieFilterAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = new MovieFilterSnapshot(SelectedMovieGroupName, SearchText, _channelsViewModel.CatalogueGeneration);
        int sequence = ++_filterSequence;
        BeginBusy();
        Task task = ApplyMovieFilterCoreAsync(sequence, snapshot);
        _pendingFilterTasks.Add(task);
        return task;
    }

    // Espera a TODOS los refiltros lanzados, no solo al último:
    // los descartados por secuencia también cuentan en el
    // contador del spinner hasta que terminan, y esperar solo
    // el último dejaba IsBusy a true al comprobar (flake del
    // CI #20, reproducido en local).
    public async Task WhenMovieFilterAppliedAsync()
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

    private async Task ApplyMovieFilterCoreAsync(int sequence, MovieFilterSnapshot snapshot)
    {
        try
        {
            await ChannelsViewModel.YieldForSpinnerAsync();
            (IReadOnlyList<ChannelItemViewModel> items, int total) = await Task.Run(
                () => _channelsViewModel.QueryMoviesWindow(
                    snapshot.Group,
                    snapshot.SearchText,
                    skip: 0,
                    take: ChannelsViewModel.WindowSize));
            if (sequence != _filterSequence)
            {
                return;
            }

            _totalMovies = total;
            VisibleMovies.Clear();
            foreach (ChannelItemViewModel item in items)
            {
                _channelsViewModel.RefreshCreatedItemState(item);
                VisibleMovies.Add(item);
            }

            HasNoMovies = total == 0;
            ErrorMessage = null;
        }
        finally
        {
            EndBusy();
        }
    }

    private sealed record MovieFilterSnapshot(string Group, string SearchText, int CatalogueGeneration);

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

    partial void OnSelectedMovieGroupNameChanged(string value)
    {
        if (_suppressGroupRefilter)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(ApplyMovieFilterAsync(), _logger);
    }

    partial void OnSearchTextChanged(string value) =>
        _ = SafeFireAndForget.RunAsync(ApplyMovieFilterAsync(), _logger);

    partial void OnSelectedMovieChanged(ChannelItemViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        SelectedMovie = null;
        if (_navigatingToDetail)
        {
            return;
        }

        _navigatingToDetail = true;
        _ = SafeFireAndForget.RunAsync(NavigateToMovieDetailAsync(value), _logger);
    }

    private async Task NavigateToMovieDetailAsync(ChannelItemViewModel movie)
    {
        ArgumentNullException.ThrowIfNull(movie);
        try
        {
            await _navigation.GoToAsync(MovieDetailViewModel.MovieDetailRoute(movie));
        }
        finally
        {
            _navigatingToDetail = false;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the movies list.")]
    private partial void LogLoadFailed(Exception exception);
}
