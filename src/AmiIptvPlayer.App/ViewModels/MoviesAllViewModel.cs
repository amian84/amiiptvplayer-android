using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// «Ver todo» de Cine: todas las películas en lista para ir bajando,
// con póster y título, un Picker de grupo arriba ("Todos" primero) y
// paginación dinámica de 20 en 20, como Canales. Reutiliza el filtrado
// y el orden de ChannelsViewModel (GetMoviesSorted): no duplica la
// lógica de filtrado ni de ordenación, solo pagina su resultado.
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
            ApplyMovieFilter();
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
            MovieGroupNames.Add(group);
        }

        if (!MovieGroupNames.Contains(SelectedMovieGroupName))
        {
            SelectedMovieGroupName = ChannelsViewModel.AllGroupsLabel;
        }
    }

    private void ApplyMovieFilter()
    {
        string? group = SelectedMovieGroupName == ChannelsViewModel.AllGroupsLabel
            ? null
            : SelectedMovieGroupName;
        _filteredMovies = _channelsViewModel.GetMoviesSorted(group).ToList();
        _visibleMovieCount = Math.Min(ChannelsViewModel.VisiblePageSize, _filteredMovies.Count);
        VisibleMovies.Clear();
        foreach (ChannelItemViewModel item in _filteredMovies.Take(_visibleMovieCount))
        {
            VisibleMovies.Add(item);
        }

        HasNoMovies = _filteredMovies.Count == 0;
    }

    partial void OnSelectedMovieGroupNameChanged(string value) => ApplyMovieFilter();

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the movies list.")]
    private partial void LogLoadFailed(Exception exception);
}
