using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmiIptvPlayer.App.ViewModels;

// Una temporada en el detalle de una serie: su etiqueta ("Temporada 1",
// "Sin temporada") y sus episodios ya resueltos a sus items, con los
// comandos de ficha y reproducción. Sin TMDB, solo datos del M3U.
// Colapsada por defecto (pauta 33): al tocar el encabezado se expande
// y muestra sus episodios; no salen todos desplegados de golpe.
public sealed partial class SeriesSeasonViewModel : ObservableObject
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

    [ObservableProperty]
    private bool _isExpanded;

    // Glifo del encabezado: cerrado ▸, abierto ▾.
    public string ExpandGlyph => IsExpanded ? "▾" : "▸";

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ExpandGlyph));
}
