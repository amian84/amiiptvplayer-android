using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Ports;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.App.ViewModels;

// Ficha de un episodio como pantalla (pauta 41), igual que la de
// películas (pauta 28): portada de la serie arriba con la puntuación
// al lado, título del episodio debajo, descripción y actores abajo y
// el botón de reproducir abajo del todo, con el reproductor único
// (PlayerViewModel + PlayerPage, como la ficha de película).
//
// Sin clave TMDB: el título es el de la lista M3U, la descripción dice
// que hay que configurar la apikey en Ajustes y la puntuación es "-".
// Con clave TMDB puesta en Ajustes, estos campos se rellenarán con la
// información de TMDB: el punto de extensión es LoadEpisodeAsync,
// donde ya se lee la clave (TmdbApiKeyConfigured) y Description/
// ActorsText se dejan vacíos para que el matching TMDB los rellene.
// La llamada a TMDB NO está implementada todavía.
public sealed partial class EpisodeDetailViewModel : ObservableObject
{
    // Texto que se muestra en descripción sin clave TMDB: el mismo
    // aviso que en la ficha de película, referido al episodio.
    public const string NoTmdbDescription = "Si quieres información extra del episodio configura tu apikey de TMDB en Ajustes";

    // Texto que se muestra en actores sin clave TMDB.
    public const string NoTmdbActors = "Configura tu apikey de TMDB en Ajustes para ver el reparto.";

    // Puntuación sin TMDB.
    public const string NoRating = "-";

    private readonly ChannelsViewModel _channelsViewModel;
    private readonly IAppSettingsStore _appSettingsStore;
    private readonly PlayerViewModel _playerViewModel;
    private readonly ILogger<EpisodeDetailViewModel> _logger;
    private ChannelItemViewModel? _episode;
    private bool _navigatingToPlayer;

    // Secuencia de carga y contador de spinner: una carga vieja no
    // pisa una nueva ni baja el spinner de la que sigue en curso.
    private int _loadSequence;
    private int _busyCount;

    private readonly INavigationService _navigation;

    public EpisodeDetailViewModel(
        ChannelsViewModel channelsViewModel,
        IAppSettingsStore appSettingsStore,
        PlayerViewModel playerViewModel,
        ILogger<EpisodeDetailViewModel> logger,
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

    // Título base de la serie a la que pertenece el episodio.
    [ObservableProperty]
    private string _seriesTitle = string.Empty;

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

    public bool HasEpisode => _episode is not null;

    public bool HasNoEpisode => _episode is null;

    // Ruta al detalle de un episodio, con su URL de stream como clave.
    // Se prueba sin navegar: la navegación de plataforma no existe en los tests.
    public static string EpisodeDetailRoute(ChannelItemViewModel episode)
    {
        ArgumentNullException.ThrowIfNull(episode);
        return EpisodeDetailRoute(episode.Channel.StreamUrl.ToString());
    }

    public static string EpisodeDetailRoute(string streamUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamUrl);
        return $"EpisodeDetailPage?episode={Uri.EscapeDataString(streamUrl)}";
    }

    // Entrada con spinner al navegar al detalle: se activa y se cede
    // una vez para que se pinte aunque el episodio ya esté en memoria;
    // al terminar se baja siempre.
    public async Task LoadEpisodeAsync(string? episodeKey, CancellationToken cancellationToken = default)
    {
        int sequence = ++_loadSequence;
        _busyCount++;
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await Task.Yield();
            await LoadEpisodeInternalAsync(episodeKey, sequence, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            if (sequence == _loadSequence)
            {
                ErrorMessage = "No se pudo cargar el episodio.";
                LogLoadFailed(ex);
            }
        }
        finally
        {
            _busyCount--;
            IsBusy = _busyCount > 0;
        }
    }

    private async Task LoadEpisodeInternalAsync(string? episodeKey, int sequence, CancellationToken cancellationToken)
    {
        _episode = null;
        Title = string.Empty;
        SeriesTitle = string.Empty;
        LogoUrl = null;
        Description = string.Empty;
        ActorsText = string.Empty;
        RatingText = NoRating;
        TmdbApiKeyConfigured = false;
        OnPropertyChanged(nameof(HasEpisode));
        OnPropertyChanged(nameof(HasNoEpisode));
        if (string.IsNullOrWhiteSpace(episodeKey))
        {
            ErrorMessage = "No se encontró el episodio.";
            return;
        }

        await _channelsViewModel.InitializeAsync(cancellationToken);
        if (sequence != _loadSequence)
        {
            return;
        }
        if (!Uri.TryCreate(episodeKey, UriKind.Absolute, out Uri? streamUrl))
        {
            LogEpisodeNotFound();
            ErrorMessage = "No se encontró el episodio.";
            return;
        }

        ChannelItemViewModel? episode = _channelsViewModel.FindItemByStreamUrl(streamUrl);
        if (episode is null)
        {
            LogEpisodeNotFound();
            ErrorMessage = "No se encontró el episodio.";
            return;
        }

        if (episode.Channel.Kind is not DomainContentKind.Episode)
        {
            LogEpisodeNotFound();
            ErrorMessage = "Ese contenido no es un episodio.";
            return;
        }

        _episode = episode;
        Title = episode.Title;
        SeriesTitle = SeriesGrouping.BaseTitle(episode.Title);
        LogoUrl = episode.LogoUrl;
        OnPropertyChanged(nameof(HasEpisode));
        OnPropertyChanged(nameof(HasNoEpisode));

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

    // Reproduce el episodio con el reproductor único, directo: los
    // episodios nunca tienen variantes ni selector (pauta 78). Guard
    // de reentrada contra dos toques seguidos, como en
    // MovieDetailViewModel.
    [RelayCommand]
    private async Task PlayEpisodeAsync(CancellationToken cancellationToken)
    {
        if (_episode is null)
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
                _episode,
                async token =>
                {
                    token.ThrowIfCancellationRequested();
                    await _navigation.GoToAsync(PlayerViewModel.PlayerRoute("EpisodeDetailPage"));
                },
                cancellationToken);
            ErrorMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo reproducir el episodio.";
            LogPlayFailed(ex);
        }
        finally
        {
            _navigatingToPlayer = false;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the episode detail.")]
    private partial void LogLoadFailed(Exception exception);

    // La clave es la URL del stream y puede llevar credenciales:
    // nunca se loguea, solo que no se encontró.
    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Episode detail requested for an unknown episode.")]
    private partial void LogEpisodeNotFound();

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to play the episode from its detail.")]
    private partial void LogPlayFailed(Exception exception);
}
