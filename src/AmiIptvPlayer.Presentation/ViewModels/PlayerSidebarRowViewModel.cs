using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmiIptvPlayer.App.ViewModels;

// Una fila de la barra lateral del reproductor (pauta 51): un
// canal, una película o un episodio reproducible, o el encabezado
// de una temporada cuando lo que suena es una serie. Solo existen
// las filas de la ventana visible (pauta 70).
public sealed partial class PlayerSidebarRowViewModel : ObservableObject
{
    public PlayerSidebarRowViewModel(
        string label,
        ChannelItemViewModel? item,
        ICommand? playCommand)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Label = label;
        Item = item;
        PlayCommand = playCommand;
    }

    public string Label { get; }

    public ChannelItemViewModel? Item { get; }

    public ICommand? PlayCommand { get; }

    public bool IsHeader => Item is null;

    public string? LogoUrl => Item?.LogoUrl;

    // Lo que está sonando ahora, marcado en la lista.
    [ObservableProperty]
    private bool _isCurrent;
}
