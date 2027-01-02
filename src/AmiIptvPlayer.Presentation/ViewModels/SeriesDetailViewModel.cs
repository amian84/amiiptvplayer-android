using System.Collections.ObjectModel;
using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// Detalle de una serie: título, carátula y temporadas. Sin TMDB:
// solo datos del M3U. La serie llega por su clave y se busca en el
// catálogo de AmiIptvParser. Carga perezosa (decisión de David
// 2026-12-13): al abrir solo se crean los objetos de temporadas; los
// episodios de una temporada se crean al expandirla, y solo los de
// esa temporada.
public sealed partial class SeriesDetailViewModel : ObservableObject
{
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly ILogger<SeriesDetailViewModel> _logger;
    private bool _navigatingToEpisodeDetail;

    // Secuencia de carga: una carga vieja que termina después de otra
    // nueva no pisa su resultado.
    private int _loadSequence;
    private int _busyCount;

    // Fuente de cada temporada mostrada y estado de su carga perezosa
    // de episodios (cargada o en curso: no se pide dos veces).
    private readonly Dictionary<SeriesSeasonViewModel, SeriesSeasonItem> _seasonSources = [];
    private readonly HashSet<SeriesSeasonViewModel> _seasonsLoadedOrLoading = [];
    private readonly Dictionary<SeriesSeasonViewModel, Task> _seasonLoadTasks = [];

    private readonly INavigationService _navigation;

    public SeriesDetailViewModel(ChannelsViewModel channelsViewModel, ILogger<SeriesDetailViewModel> logger, INavigationService? navigation = null)
    {
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        _channelsViewModel = channelsViewModel;
        _navigation = navigation ?? NullNavigationService.Instance;
        _logger = logger;
    }

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string? _logoUrl;

    [ObservableProperty]
    private int _episodeCount;

    [ObservableProperty]
    private int _seasonCount;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    public ObservableCollection<SeriesSeasonViewModel> Seasons { get; } = [];

    public bool HasNoSeasons => Seasons.Count == 0;

    // Resumen "N episodios · M temporadas", con singular cuando toca.
    public static string BuildSummary(int episodeCount, int seasonCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(episodeCount);
        ArgumentOutOfRangeException.ThrowIfNegative(seasonCount);
        return $"{episodeCount} {(episodeCount == 1 ? "episodio" : "episodios")} · {seasonCount} {(seasonCount == 1 ? "temporada" : "temporadas")}";
    }

    // Entrada con spinner al navegar al detalle: la búsqueda y la
    // construcción de las temporadas van en segundo plano, con
    // secuencia para que una carga vieja no pise una nueva. Solo se
    // crean los objetos de temporadas, sin episodios.
    public async Task LoadSeriesAsync(string? seriesKey)
    {
        int sequence = ++_loadSequence;
        BeginBusy();
        try
        {
            await Task.Yield();
            SeriesShell? shell = await Task.Run(() => BuildShell(seriesKey));
            if (sequence != _loadSequence)
            {
                return;
            }

            ApplyShell(shell);
        }
        catch (Exception ex)
        {
            if (sequence == _loadSequence)
            {
                ErrorMessage = "No se pudo cargar la serie.";
                LogLoadSeriesFailed(ex);
            }
        }
        finally
        {
            EndBusy();
        }
    }

    public void LoadSeries(string? seriesKey)
    {
        _loadSequence++;
        try
        {
            ApplyShell(BuildShell(seriesKey));
        }
        catch (Exception ex)
        {
            ErrorMessage = "No se pudo cargar la serie.";
            LogLoadSeriesFailed(ex);
        }
    }

    // Carga perezosa de los episodios de una temporada al expandirla:
    // solo se crean los items de esa temporada, en segundo plano y
    // una sola vez. Si mientras tanto se cargó otra serie, el
    // resultado se descarta.
    public Task LoadSeasonEpisodesAsync(SeriesSeasonViewModel season)
    {
        ArgumentNullException.ThrowIfNull(season);
        if (_seasonLoadTasks.TryGetValue(season, out Task? inFlight))
        {
            // Ya hay una carga de esta temporada en proceso (la lanzó
            // la expansión): se espera a esa, no se lanza otra.
            return inFlight;
        }

        if (!_seasonSources.TryGetValue(season, out SeriesSeasonItem? source)
            || !_seasonsLoadedOrLoading.Add(season))
        {
            return Task.CompletedTask;
        }

        Task load = LoadSeasonEpisodesCoreAsync(season, source);
        _seasonLoadTasks[season] = load;
        return load;
    }

    private async Task LoadSeasonEpisodesCoreAsync(SeriesSeasonViewModel season, SeriesSeasonItem source)
    {

        int sequence = _loadSequence;
        BeginBusy();
        try
        {
            List<ChannelItemViewModel> episodes = await Task.Run(() => ResolveEpisodes(source));
            if (sequence != _loadSequence || !Seasons.Contains(season))
            {
                return;
            }

            var target = (ObservableCollection<ChannelItemViewModel>)season.Episodes;
            foreach (ChannelItemViewModel episode in episodes)
            {
                target.Add(episode);
            }
        }
        catch (Exception ex)
        {
            _seasonsLoadedOrLoading.Remove(season);
            if (sequence == _loadSequence)
            {
                ErrorMessage = "No se pudieron cargar los episodios de la temporada.";
                LogLoadSeriesFailed(ex);
            }
        }
        finally
        {
            _seasonLoadTasks.Remove(season);
            EndBusy();
        }
    }

    private void BeginBusy()
    {
        _busyCount++;
        IsBusy = true;
    }

    private void EndBusy()
    {
        _busyCount--;
        IsBusy = _busyCount > 0;
    }

    // Datos de la serie sin crear items de episodios: título, logo y
    // una cáscara por temporada con su conteo de episodios visibles
    // (sin título real ni variantes, pautas 78-79).
    private SeriesShell? BuildShell(string? seriesKey)
    {
        if (string.IsNullOrWhiteSpace(seriesKey))
        {
            return null;
        }

        SeriesItem? group = _channelsViewModel.FindSeries(seriesKey);
        if (group is null)
        {
            LogSeriesNotFound(seriesKey);
            return null;
        }

        var seasons = new List<SeasonShell>();
        foreach (SeriesSeasonItem season in group.Seasons)
        {
            int episodeCount = CountVisibleEpisodes(season);
            if (episodeCount == 0)
            {
                continue;
            }

            string label = season.Number is { } number ? $"Temporada {number}" : "Sin temporada";
            seasons.Add(new SeasonShell(label, season, episodeCount));
        }

        return new SeriesShell(group.Title, group.LogoUrl, seasons);
    }

    private void ApplyShell(SeriesShell? shell)
    {
        foreach (SeriesSeasonViewModel old in Seasons)
        {
            old.PropertyChanged -= OnSeasonPropertyChanged;
        }

        Seasons.Clear();
        _seasonSources.Clear();
        _seasonsLoadedOrLoading.Clear();
        _seasonLoadTasks.Clear();
        Title = shell?.Title ?? string.Empty;
        LogoUrl = shell?.LogoUrl;
        ErrorMessage = shell is null ? "No se encontró la serie." : null;
        if (shell is not null)
        {
            foreach (SeasonShell season in shell.Seasons)
            {
                var viewModel = new SeriesSeasonViewModel(
                    season.Label,
                    new ObservableCollection<ChannelItemViewModel>());
                viewModel.PropertyChanged += OnSeasonPropertyChanged;
                _seasonSources[viewModel] = season.Source;
                Seasons.Add(viewModel);
            }
        }

        EpisodeCount = shell?.Seasons.Sum(season => season.EpisodeCount) ?? 0;
        SeasonCount = Seasons.Count;
        Summary = shell is null ? string.Empty : BuildSummary(EpisodeCount, SeasonCount);
        OnPropertyChanged(nameof(HasNoSeasons));
    }

    private void OnSeasonPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is SeriesSeasonViewModel { IsExpanded: true } season
            && e.PropertyName == nameof(SeriesSeasonViewModel.IsExpanded))
        {
            _ = LoadSeasonEpisodesAsync(season);
        }
    }

    private static int CountVisibleEpisodes(SeriesSeasonItem season)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        foreach (PlaylistEntry episode in season.Episodes)
        {
            if (EntryTitle.HasRealTitle(episode.Title) && seen.Add(EpisodeIdentity(season, episode)))
            {
                count++;
            }
        }

        return count;
    }

    private sealed record SeasonShell(string Label, SeriesSeasonItem Source, int EpisodeCount);

    private sealed record SeriesShell(string Title, string? LogoUrl, List<SeasonShell> Seasons);

    // Cada episodio de la serie a su item, creado al abrir el detalle
    // (pauta 70), con favorito y EPG aplicados. El toque en un episodio
    // abre su ficha (EpisodeDetailPage, pauta 41), no el popup de EPG:
    // cada item se envuelve con ShowEpisodeDetailCommand como comando
    // de ficha, copiando el estado del item creado. Pautas 78-79: los
    // episodios sin título real se omiten y el mismo episodio
    // repetido (variantes de calidad/idioma) sale una sola vez, sin
    // selector de variantes; se queda la primera entrada.
    private List<ChannelItemViewModel> ResolveEpisodes(SeriesSeasonItem season)
    {
        var items = new List<ChannelItemViewModel>(season.Episodes.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PlaylistEntry episode in season.Episodes)
        {
            if (!EntryTitle.HasRealTitle(episode.Title) || !seen.Add(EpisodeIdentity(season, episode)))
            {
                continue;
            }

            ChannelItemViewModel item = _channelsViewModel.CreateItem(episode);
            var wrapper = new ChannelItemViewModel(
                item.Channel,
                item.ToggleFavouriteCommand,
                ShowEpisodeDetailCommand,
                item.PlayInlineCommand,
                item.PlayHomeInlineCommand)
            {
                Variants = null,
                VariantLabels = null,
                IsFavourite = item.IsFavourite,
                CurrentProgrammeTitle = item.CurrentProgrammeTitle,
                EpgProgress = item.EpgProgress,
                HasEpgProgramme = item.HasEpgProgramme,
                EpgIconUrl = item.EpgIconUrl,
                EpgStatusText = item.EpgStatusText,
                ShowEpgStatus = item.ShowEpgStatus,
                CurrentProgrammeStart = item.CurrentProgrammeStart,
                CurrentProgrammeEnd = item.CurrentProgrammeEnd,
                CurrentProgrammeDescription = item.CurrentProgrammeDescription,
            };
            SyncFavouriteStar(item, wrapper);
            items.Add(wrapper);
        }

        return items;
    }

    // La estrella del episodio envuelto sigue al item original y al
    // revés: el comando de favorito puede llegar con cualquiera de
    // los dos como parámetro y ambos deben pintar lo mismo.
    private static void SyncFavouriteStar(ChannelItemViewModel original, ChannelItemViewModel wrapper)
    {
        bool syncing = false;
        original.PropertyChanged += (_, e) =>
        {
            if (!syncing && e.PropertyName == nameof(ChannelItemViewModel.IsFavourite))
            {
                syncing = true;
                wrapper.IsFavourite = original.IsFavourite;
                syncing = false;
            }
        };
        wrapper.PropertyChanged += (_, e) =>
        {
            if (!syncing && e.PropertyName == nameof(ChannelItemViewModel.IsFavourite))
            {
                syncing = true;
                original.IsFavourite = wrapper.IsFavourite;
                syncing = false;
            }
        };
    }

    // Identidad de un episodio dentro de su temporada para no mostrar
    // variantes del mismo: su número de episodio si el título lo
    // trae, o el título base si no.
    private static string EpisodeIdentity(SeriesSeasonItem season, PlaylistEntry episode)
    {
        int? episodeNumber = SeriesGrouping.EpisodeNumber(episode.Title);
        return episodeNumber is { } number
            ? $"{season.Number?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}:{number}"
            : SeriesGrouping.BaseTitle(episode.Title);
    }

    // Ruta a la ficha de un episodio, con su URL de stream como clave.
    // Se prueba sin navegar: la navegación de plataforma no existe en los tests. La
    // ruta va por nombre, nunca por tipo de página.
    public static string EpisodeDetailRoute(ChannelItemViewModel episode)
    {
        ArgumentNullException.ThrowIfNull(episode);
        return EpisodeDetailViewModel.EpisodeDetailRoute(episode);
    }

    // Abre la ficha del episodio tocado en el detalle de la serie. El
    // popup «EPG no disponible» no sale para episodios: este es el
    // camino que lo sustituye.
    [RelayCommand]
    private async Task ShowEpisodeDetailAsync(ChannelItemViewModel episode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(episode);
        if (_navigatingToEpisodeDetail)
        {
            return;
        }

        _navigatingToEpisodeDetail = true;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _navigation.GoToAsync(EpisodeDetailRoute(episode));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo abrir el episodio.";
            LogShowEpisodeDetailFailed(ex);
        }
        finally
        {
            _navigatingToEpisodeDetail = false;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Series detail requested for unknown series key: {SeriesKey}")]
    private partial void LogSeriesNotFound(string seriesKey);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to open the episode detail.")]
    private partial void LogShowEpisodeDetailFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to load the series detail.")]
    private partial void LogLoadSeriesFailed(Exception exception);
}
