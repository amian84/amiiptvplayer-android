namespace AmiIptvPlayer.App.ViewModels;

// Una temporada en el detalle de una serie: su etiqueta ("Temporada 1",
// "Sin temporada") y sus episodios ya resueltos a sus items, con los
// comandos de ficha y reproducción. Sin TMDB, solo datos del M3U.
public sealed class SeriesSeasonViewModel
{
    public SeriesSeasonViewModel(string label, IReadOnlyList<ChannelItemViewModel> episodes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(episodes);
        Label = label;
        Episodes = episodes;
    }

    public string Label { get; }

    public IReadOnlyList<ChannelItemViewModel> Episodes { get; }
}
