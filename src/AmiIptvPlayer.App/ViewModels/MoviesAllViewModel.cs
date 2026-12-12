using System.Collections.ObjectModel;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Domain.Channels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// «Ver todo» de Cine: todas las películas en lista para ir bajando,
// con póster y título, un slide horizontal de grupos arriba ("Todos"
// primero, como en Inicio), una lupa para buscar solo dentro de las
// películas (dentro del grupo marcado, si hay uno) y paginación
// dinámica de 20 en 20, como Canales. Reutiliza el filtrado y el orden
// de ChannelsViewModel (GetMoviesSorted): no duplica la lógica de
// filtrado ni de ordenación, solo pagina su resultado y aplica la
// búsqueda. Al tocar una película se abre su ficha (MovieDetailPage),
// no el popup de EPG.
public sealed partial class MoviesAllViewModel : ObservableObject
{
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly ILogger<MoviesAllViewModel> _logger;
    private List<ChannelItemViewModel> _filteredMovies = [];
    private int _visibleMovieCount;

    // Refiltro asíncrono (pauta 59): número de secuencia del último
    // refiltro lanzado, su tarea y contador del spinner, igual que en
    // ChannelsViewModel. Sin secuencia, dos refiltros concurrentes (el
    // del cambio de grupo/búsqueda y otro lanzado justo después, o dos
    // cambios rápidos) se calculaban a la vez fuera del hilo de UI y
    // aplicaban su resultado en cualquier orden mutando VisibleMovies
    // a la vez: la lista quedaba con el grupo anterior, duplicada o a
    // medias (el flake de Should_OrderMoviesAlphabetically_When_
    // FilteredByGroup). Ahora solo aplica el último lanzado.
    private int _filterSequence;
    private Task _pendingFilterTask = Task.CompletedTask;
    private int _busyCount;

    public MoviesAllViewModel(ChannelsViewModel channelsViewModel, ILogger<MoviesAllViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        _channelsViewModel = channelsViewModel;
        _logger = logger;
    }

    public ObservableCollection<ChannelItemViewModel> VisibleMovies { get; } = [];

    // Grupos con películas, con "Todos" primero, en el orden de la lista.
    public ObservableCollection<string> MovieGroupNames { get; } = [];

    [ObservableProperty]
    private string _selectedMovieGroupName = ChannelsViewModel.AllGroupsLabel;

    // Búsqueda solo dentro de las películas; si hay un grupo marcado,
    // la búsqueda es dentro de ese grupo.
    [ObservableProperty]
    private string _searchText = string.Empty;

    // Película tocada en la lista: abre su ficha. Se resetea al
    // navegar, como SelectedSeriesGroup en ChannelsViewModel.
    [ObservableProperty]
    private ChannelItemViewModel? _selectedMovie;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasNoMovies;

    [ObservableProperty]
    private string? _errorMessage;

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
            await _channelsViewModel.InitializeAsync(cancellationToken);
            RebuildMovieGroups();
            await ApplyMovieFilterAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The movies could not be loaded.";
            LogLoadFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    // Siguiente página de 20 películas al hacer scroll (CollectionView:
    // RemainingItemsThresholdReachedCommand). No-op cuando ya está todo.
    [RelayCommand]
    private void LoadMoreMovies()
    {
        if (_visibleMovieCount >= _filteredMovies.Count)
        {
            return;
        }

        int nextCount = Math.Min(_visibleMovieCount + ChannelsViewModel.VisiblePageSize, _filteredMovies.Count);
        for (int i = _visibleMovieCount; i < nextCount; i++)
        {
            VisibleMovies.Add(_filteredMovies[i]);
        }

        _visibleMovieCount = nextCount;
    }

    private void RebuildMovieGroups()
    {
        MovieGroupNames.Clear();
        MovieGroupNames.Add(ChannelsViewModel.AllGroupsLabel);
        foreach (string group in _channelsViewModel.MovieGroupNames())
        {
            // Con el filtro de adultos activado, los grupos de adultos
            // no aparecen en el slide (pauta 40); MovieGroupNames ya
            // viene filtrado por ChannelsViewModel, esto lo reafirma.
            if (_channelsViewModel.HideAdultContent && AdultContentFilter.IsAdultGroup(group))
            {
                continue;
            }

            MovieGroupNames.Add(group);
        }

        if (!MovieGroupNames.Contains(SelectedMovieGroupName))
        {
            SelectedMovieGroupName = ChannelsViewModel.AllGroupsLabel;
        }
    }

    // Reaplica el filtro con spinner: se activa en el acto y el
    // cálculo corre fuera del hilo de UI (pauta 59). Público para que
    // los tests puedan esperar a que termine el filtrado lanzado desde
    // los cambios de propiedad; también está
    // WhenMovieFilterAppliedAsync para esperar el último lanzado sin
    // lanzar otro. Cada llamada captura grupo/búsqueda en el momento
    // del cambio y lleva su número de secuencia: si llega otro cambio
    // mientras se calcula, el resultado viejo se descarta.
    public Task ApplyMovieFilterAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = new MovieFilterSnapshot(
            SelectedMovieGroupName == ChannelsViewModel.AllGroupsLabel ? null : SelectedMovieGroupName,
            SearchText,
            _channelsViewModel.HideAdultContent);
        int sequence = ++_filterSequence;
        BeginBusy();
        Task task = ApplyMovieFilterCoreAsync(sequence, snapshot);
        _pendingFilterTask = task;
        return task;
    }

    // Espera a que el último refiltro lanzado haya aplicado su
    // resultado, igual que WhenFilterAppliedAsync en ChannelsViewModel.
    public async Task WhenMovieFilterAppliedAsync()
    {
        Task pending;
        do
        {
            pending = _pendingFilterTask;
            await pending;
        }
        while (!ReferenceEquals(pending, _pendingFilterTask));
    }

    // Pauta 59: ordenar todas las películas corre fuera del hilo de
    // UI (Task.Run solo para el cálculo CPU puro) y el resultado se
    // aplica a la colección observable al volver; antes bloqueaba el
    // hilo tras el Yield y el spinner quedaba congelado.
    private async Task ApplyMovieFilterCoreAsync(int sequence, MovieFilterSnapshot snapshot)
    {
        try
        {
            await Task.Yield();
            List<ChannelItemViewModel> filtered = await Task.Run(() =>
            {
                IEnumerable<ChannelItemViewModel> query = _channelsViewModel.GetMoviesSorted(snapshot.Group);
                if (!string.IsNullOrWhiteSpace(snapshot.SearchText))
                {
                    query = query.Where(item => item.Title.Contains(snapshot.SearchText, StringComparison.OrdinalIgnoreCase));
                }

                // Con el filtro de adultos activado, las películas de
                // grupos de adultos no aparecen en la lista (pauta 40).
                if (snapshot.HideAdultContent)
                {
                    query = query.Where(item => !AdultContentFilter.IsAdultGroup(item.Group));
                }

                return query.ToList();
            });
            if (sequence != _filterSequence)
            {
                // Otro cambio de grupo/búsqueda ha llegado mientras se
                // calculaba: este resultado ya no es el pedido.
                return;
            }

            _filteredMovies = filtered;
            _visibleMovieCount = Math.Min(ChannelsViewModel.VisiblePageSize, _filteredMovies.Count);
            VisibleMovies.Clear();
            foreach (ChannelItemViewModel item in _filteredMovies.Take(_visibleMovieCount))
            {
                VisibleMovies.Add(item);
            }

            HasNoMovies = _filteredMovies.Count == 0;
        }
        finally
        {
            EndBusy();
        }
    }

    // Grupo, búsqueda y filtro de adultos en el momento del cambio: el
    // cálculo fuera del hilo de UI trabaja sobre esta copia y no lee
    // propiedades que pueden cambiar mientras calcula.
    private sealed record MovieFilterSnapshot(string? Group, string SearchText, bool HideAdultContent);

    // Spinner con contador, como en ChannelsViewModel: la entrada en
    // la vista y un refiltro pueden solaparse y el overlay solo se
    // baja cuando termina el último.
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

    partial void OnSelectedMovieGroupNameChanged(string value) =>
        _ = SafeFireAndForget.RunAsync(ApplyMovieFilterAsync(), _logger);

    partial void OnSearchTextChanged(string value) =>
        _ = SafeFireAndForget.RunAsync(ApplyMovieFilterAsync(), _logger);

    partial void OnSelectedMovieChanged(ChannelItemViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        SelectedMovie = null;
        _ = SafeFireAndForget.RunAsync(NavigateToMovieDetailAsync(value), _logger);
    }

    // Ruta a la ficha de la película. Se prueba sin navegar:
    // Shell.Current no existe en los tests. La ruta va por nombre,
    // nunca por tipo de página.
    private static async Task NavigateToMovieDetailAsync(ChannelItemViewModel movie)
    {
        ArgumentNullException.ThrowIfNull(movie);
        await Shell.Current.GoToAsync(MovieDetailViewModel.MovieDetailRoute(movie));
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the movies list.")]
    private partial void LogLoadFailed(Exception exception);
}
