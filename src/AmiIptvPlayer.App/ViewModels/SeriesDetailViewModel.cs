using System.Collections.ObjectModel;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// Detalle de una serie: título, carátula, temporadas y, dentro de cada
// una, sus episodios en orden, cada uno reproducible desde su ficha.
// Sin TMDB: solo datos del M3U. La serie llega por su clave (el título
// base normalizado) y se busca en los grupos que ChannelsViewModel ya
// construyó al cargar la lista.
public sealed partial class SeriesDetailViewModel : ObservableObject
{
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly ILogger<SeriesDetailViewModel> _logger;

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

    public ObservableCollection<SeriesSeasonViewModel> Seasons { get; } = [];

    public bool HasNoSeasons => Seasons.Count == 0;

    // Resumen "N episodios · M temporadas", con singular cuando toca.
    public static string BuildSummary(int episodeCount, int seasonCount) =>
        $"{episodeCount} {(episodeCount == 1 ? "episodio" : "episodios")} · {seasonCount} {(seasonCount == 1 ? "temporada" : "temporadas")}";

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
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void LoadSeries(string? seriesKey)
    {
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

        SeriesGroup? group = _channelsViewModel.SeriesGroups.FirstOrDefault(candidate => candidate.Key == seriesKey);
        if (group is null)
        {
            LogSeriesNotFound(seriesKey);
            OnPropertyChanged(nameof(HasNoSeasons));
            return;
        }

        Title = group.Title;
        LogoUrl = group.LogoUrl;
        EpisodeCount = group.EpisodeCount;
        SeasonCount = group.SeasonCount;
        Summary = BuildSummary(group.EpisodeCount, group.SeasonCount);
        var itemsByUrl = _channelsViewModel.AllChannels.ToDictionary(item => item.Channel.StreamUrl);
        foreach (SeriesSeason season in group.Seasons)
        {
            Seasons.Add(new SeriesSeasonViewModel(season.Label, ResolveEpisodes(season, itemsByUrl)));
        }

        OnPropertyChanged(nameof(HasNoSeasons));
    }

    // Cada episodio del M3U a su item, para que la vista tenga los
    // comandos de ficha y reproducción. Si un episodio no está en la
    // lista cargada, se omite.
    private static List<ChannelItemViewModel> ResolveEpisodes(
        SeriesSeason season,
        Dictionary<Uri, ChannelItemViewModel> itemsByUrl)
    {
        var items = new List<ChannelItemViewModel>(season.Episodes.Count);
        foreach (Channel episode in season.Episodes)
        {
            if (itemsByUrl.TryGetValue(episode.StreamUrl, out ChannelItemViewModel? item))
            {
                items.Add(item);
            }
        }

        return items;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Series detail requested for unknown series key: {SeriesKey}")]
    private partial void LogSeriesNotFound(string seriesKey);
}
