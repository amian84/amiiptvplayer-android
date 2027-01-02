using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Ports;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.App.ViewModels;

// Ficha de una película como pantalla (pauta 28): portada arriba, título
// justo debajo, descripción y actores abajo, puntuación al lado de la
// portada y el botón de reproducir abajo del todo, con el reproductor
// único (PlayerViewModel + PlayerPage, como la Guía).
//
// Sin clave TMDB: el título es el de la lista M3U, la descripción dice
// que hay que configurar la apikey en Ajustes y la puntuación es "-".
// Con clave TMDB puesta en Ajustes, estos campos se rellenarán con la
// información de TMDB: el punto de extensión es LoadMovieAsync, donde
// ya se lee la clave (TmdbApiKeyConfigured) y Description/ActorsText se
// dejan vacíos para que el matching TMDB los rellene. La llamada a TMDB
// NO está implementada todavía.
public sealed partial class MovieDetailViewModel : ObservableObject
{
    // Texto que se muestra en descripción sin clave TMDB.
    public const string NoTmdbDescription = "Si quieres información extra de la película configura tu apikey de TMDB en Ajustes";

    // Texto que se muestra en actores sin clave TMDB.
    public const string NoTmdbActors = "Configura tu apikey de TMDB en Ajustes para ver el reparto.";

    // Puntuación sin TMDB.
    public const string NoRating = "-";

    private readonly ChannelsViewModel _channelsViewModel;
    private readonly IAppSettingsStore _appSettingsStore;
    private readonly PlayerViewModel _playerViewModel;
    private readonly ILogger<MovieDetailViewModel> _logger;
    private ChannelItemViewModel? _movie;
    private bool _navigatingToPlayer;

    // Secuencia de carga y contador de spinner: una carga vieja no
    // pisa una nueva ni baja el spinner de la que sigue en curso.
    private int _loadSequence;
    private int _busyCount;

    private readonly INavigationService _navigation;

    public MovieDetailViewModel(
        ChannelsViewModel channelsViewModel,
        IAppSettingsStore appSettingsStore,
        PlayerViewModel playerViewModel,
        ILogger<MovieDetailViewModel> logger,
        INavigationService? navigation = null)
    {
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(appSettingsStore);
        ArgumentNullException.ThrowIfNull(playerViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        _channelsViewModel = channelsViewModel;
        _navigation = navigation ?? NullNavigationService.Instance;
        _appSettingsStore = appSettingsStore;
        _playerViewModel = playerViewModel;
        _logger = logger;
    }

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string? _logoUrl;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private string _actorsText = string.Empty;

    [ObservableProperty]
    private string _ratingText = NoRating;

    [ObservableProperty]
    private bool _tmdbApiKeyConfigured;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    public bool HasMovie => _movie is not null;

    public bool HasNoMovie => _movie is null;

    // Ruta al detalle de una película, con su URL de stream como clave.
    // Se prueba sin navegar: la navegación de plataforma no existe en los tests.
    public static string MovieDetailRoute(ChannelItemViewModel movie)
    {
        ArgumentNullException.ThrowIfNull(movie);
        return MovieDetailRoute(movie.Channel.StreamUrl.ToString());
    }

    public static string MovieDetailRoute(string streamUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamUrl);
        return $"MovieDetailPage?movie={Uri.EscapeDataString(streamUrl)}";
    }

    // Entrada con spinner al navegar al detalle: se activa y se cede
    // una vez para que se pinte aunque la película ya esté en memoria;
    // al terminar se baja siempre.
    public async Task LoadMovieAsync(string? movieKey, CancellationToken cancellationToken = default)
    {
        int sequence = ++_loadSequence;
        _busyCount++;
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await Task.Yield();
            await LoadMovieInternalAsync(movieKey, sequence, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            if (sequence == _loadSequence)
            {
                ErrorMessage = "No se pudo cargar la película.";
                LogLoadFailed(ex);
            }
        }
        finally
        {
            _busyCount--;
            IsBusy = _busyCount > 0;
        }
    }

    private async Task LoadMovieInternalAsync(string? movieKey, int sequence, CancellationToken cancellationToken)
    {
        _movie = null;
        Title = string.Empty;
        LogoUrl = null;
        Description = string.Empty;
        ActorsText = string.Empty;
        RatingText = NoRating;
        TmdbApiKeyConfigured = false;
        OnPropertyChanged(nameof(HasMovie));
        OnPropertyChanged(nameof(HasNoMovie));
        if (string.IsNullOrWhiteSpace(movieKey))
        {
            ErrorMessage = "No se encontró la película.";
            return;
        }

        await _channelsViewModel.InitializeAsync(cancellationToken);
        if (sequence != _loadSequence)
        {
            return;
        }
        if (!Uri.TryCreate(movieKey, UriKind.Absolute, out Uri? streamUrl))
        {
            LogMovieNotFound();
            ErrorMessage = "No se encontró la película.";
            return;
        }

        ChannelItemViewModel? movie = _channelsViewModel.FindItemByStreamUrl(streamUrl);
        if (movie is null)
        {
            LogMovieNotFound();
            ErrorMessage = "No se encontró la película.";
            return;
        }

        if (movie.Channel.Kind is not DomainContentKind.Movie)
        {
            LogMovieNotFound();
            ErrorMessage = "Ese contenido no es una película.";
            return;
        }

        _movie = movie;
        Title = movie.Title;
        LogoUrl = movie.LogoUrl;
        OnPropertyChanged(nameof(HasMovie));
        OnPropertyChanged(nameof(HasNoMovie));

        // Punto de extensión TMDB: la clave ya se lee aquí. Sin clave,
        // los textos de ayuda; con clave, Description/ActorsText quedan
        // vacíos hasta que el matching TMDB los rellene (todavía no
        // implementado) y la puntuación sigue en "-" hasta entonces.
        string? apiKey = await _appSettingsStore.GetTmdbApiKeyAsync(cancellationToken);
        if (sequence != _loadSequence)
        {
            return;
        }
        TmdbApiKeyConfigured = !string.IsNullOrWhiteSpace(apiKey);
        if (TmdbApiKeyConfigured)
        {
            Description = string.Empty;
            ActorsText = string.Empty;
        }
        else
        {
            Description = NoTmdbDescription;
            ActorsText = NoTmdbActors;
        }

        RatingText = NoRating;
    }

    // Reproduce la película con el reproductor único, directo: las
    // películas nunca tienen variantes ni selector (pauta 78). Guard
    // de reentrada contra dos toques seguidos, como en
    // ChannelsViewModel.
    [RelayCommand]
    private async Task PlayMovieAsync(CancellationToken cancellationToken)
    {
        if (_movie is null)
        {
            return;
        }

        if (_navigatingToPlayer)
        {
            return;
        }

        _navigatingToPlayer = true;
        try
        {
            await _playerViewModel.PlayChannelAndNavigateAsync(
                _movie,
                async token =>
                {
                    token.ThrowIfCancellationRequested();
                    await _navigation.GoToAsync(PlayerViewModel.PlayerRoute("MovieDetailPage"));
                },
                cancellationToken);
            ErrorMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo reproducir la película.";
            LogPlayFailed(ex);
        }
        finally
        {
            _navigatingToPlayer = false;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the movie detail.")]
    private partial void LogLoadFailed(Exception exception);

    // La clave es la URL del stream y puede llevar credenciales:
    // nunca se loguea, solo que no se encontró.
    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Movie detail requested for an unknown movie.")]
    private partial void LogMovieNotFound();

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to play the movie from its detail.")]
    private partial void LogPlayFailed(Exception exception);
}
