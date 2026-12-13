using System.Collections.ObjectModel;
using AmiIptvParser;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// Detalle de una serie: título, carátula, temporadas y, dentro de cada
// una, sus episodios en orden, cada uno reproducible desde su ficha.
// Sin TMDB: solo datos del M3U. La serie llega por su clave y se busca
// en el catálogo de AmiIptvParser; solo se crean los items de sus
// episodios (pauta 70).
public sealed partial class SeriesDetailViewModel : ObservableObject
{
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly ILogger<SeriesDetailViewModel> _logger;
    private bool _navigatingToEpisodeDetail;

    public SeriesDetailViewModel(ChannelsViewModel channelsViewModel, ILogger<SeriesDetailViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        _channelsViewModel = channelsViewModel;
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

    // Entrada con spinner al navegar al detalle: se activa y se cede
    // una vez para que se pinte aunque la serie ya esté en memoria;
    // al terminar se baja siempre.
    public async Task LoadSeriesAsync(string? seriesKey)
    {
        IsBusy = true;
        try
        {
            await Task.Yield();
            LoadSeries(seriesKey);
            ErrorMessage = null;
        }
        catch (Exception ex)
        {
            ErrorMessage = "No se pudo cargar la serie.";
            LogLoadSeriesFailed(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void LoadSeries(string? seriesKey)
    {
        ErrorMessage = null;
        Seasons.Clear();
        Title = string.Empty;
        LogoUrl = null;
        EpisodeCount = 0;
        SeasonCount = 0;
        Summary = string.Empty;
        if (string.IsNullOrWhiteSpace(seriesKey))
        {
            OnPropertyChanged(nameof(HasNoSeasons));
            return;
        }

        SeriesItem? group = _channelsViewModel.FindSeries(seriesKey);
        if (group is null)
        {
            LogSeriesNotFound(seriesKey);
            OnPropertyChanged(nameof(HasNoSeasons));
            return;
        }

        Title = group.Title;
        LogoUrl = group.LogoUrl;
        foreach (SeriesSeasonItem season in group.Seasons)
        {
            List<ChannelItemViewModel> episodes = ResolveEpisodes(season);
            if (episodes.Count == 0)
            {
                continue;
            }

            string label = season.Number is { } number ? $"Temporada {number}" : "Sin temporada";
            Seasons.Add(new SeriesSeasonViewModel(label, episodes));
        }

        // Los contadores son los de lo que se muestra: sin episodios
        // sin título ni variantes del mismo episodio (pautas 78-79).
        EpisodeCount = Seasons.Sum(season => season.Episodes.Count);
        SeasonCount = Seasons.Count;
        Summary = BuildSummary(EpisodeCount, SeasonCount);

        OnPropertyChanged(nameof(HasNoSeasons));
    }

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
            items.Add(new ChannelItemViewModel(
                item.Channel,
                item.ToggleFavouriteCommand,
                ShowEpisodeDetailCommand,
                item.PlayInlineCommand)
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
            });
        }

        return items;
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
    // Se prueba sin navegar: Shell.Current no existe en los tests. La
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
            await Shell.Current.GoToAsync(EpisodeDetailRoute(episode));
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
