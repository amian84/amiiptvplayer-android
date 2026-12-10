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
        IsBusy = true;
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
            IsBusy = false;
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

    // Reaplica el filtro con spinner: se activa y se cede una vez para
    // que se pinte antes del trabajo pesado (ordenar todas las
    // películas), también al cambiar de grupo o de búsqueda (pauta 31).
    // Público para que los tests puedan esperar a que termine el
    // filtrado lanzado desde los cambios de propiedad.
    public async Task ApplyMovieFilterAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            await Task.Yield();
            ApplyMovieFilter();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyMovieFilter()
    {
        string? group = SelectedMovieGroupName == ChannelsViewModel.AllGroupsLabel
            ? null
            : SelectedMovieGroupName;
        IEnumerable<ChannelItemViewModel> query = _channelsViewModel.GetMoviesSorted(group);
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            query = query.Where(item => item.Title.Contains(SearchText, StringComparison.OrdinalIgnoreCase));
        }

        // Con el filtro de adultos activado, las películas de grupos de
        // adultos no aparecen en la lista (pauta 40).
        if (_channelsViewModel.HideAdultContent)
        {
            query = query.Where(item => !AdultContentFilter.IsAdultGroup(item.Group));
        }

        _filteredMovies = query.ToList();
        _visibleMovieCount = Math.Min(ChannelsViewModel.VisiblePageSize, _filteredMovies.Count);
        VisibleMovies.Clear();
        foreach (ChannelItemViewModel item in _filteredMovies.Take(_visibleMovieCount))
        {
            VisibleMovies.Add(item);
        }

        HasNoMovies = _filteredMovies.Count == 0;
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
