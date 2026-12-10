using System.Collections.ObjectModel;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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

    [ObservableProperty]
    private string? _errorMessage;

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
    // lista cargada, se omite. El toque en un episodio abre su ficha
    // (EpisodeDetailPage, pauta 41), no el popup de EPG: cada item se
    // envuelve con ShowEpisodeDetailCommand como comando de ficha, en
    // vez del ShowChannelInfoCommand compartido que muestra el popup.
    // La envoltura copia el estado del item original (favorito, EPG y
    // variantes) para que nada de lo que muestra la ficha se pierda.
    private List<ChannelItemViewModel> ResolveEpisodes(
        SeriesSeason season,
        Dictionary<Uri, ChannelItemViewModel> itemsByUrl)
    {
        var items = new List<ChannelItemViewModel>(season.Episodes.Count);
        foreach (Channel episode in season.Episodes)
        {
            if (itemsByUrl.TryGetValue(episode.StreamUrl, out ChannelItemViewModel? item))
            {
                var detailItem = new ChannelItemViewModel(
                    item.Channel,
                    item.ToggleFavouriteCommand,
                    ShowEpisodeDetailCommand,
                    item.PlayInlineCommand)
                {
                    Variants = item.Variants,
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
                items.Add(detailItem);
            }
        }

        return items;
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
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Shell.Current.GoToAsync(EpisodeDetailRoute(episode));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The episode could not be opened.";
            LogShowEpisodeDetailFailed(ex);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Series detail requested for unknown series key: {SeriesKey}")]
    private partial void LogSeriesNotFound(string seriesKey);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to open the episode detail.")]
    private partial void LogShowEpisodeDetailFailed(Exception exception);
}
