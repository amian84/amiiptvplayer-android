using System.Windows.Input;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class ChannelItemViewModel : ObservableObject
{
    public ChannelItemViewModel(
        Channel channel,
        ICommand toggleFavouriteCommand,
        ICommand? showInfoCommand = null,
        ICommand? playInlineCommand = null,
        ICommand? playHomeInlineCommand = null)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(toggleFavouriteCommand);
        Channel = channel;
        ToggleFavouriteCommand = toggleFavouriteCommand;
        ShowInfoCommand = showInfoCommand;
        PlayInlineCommand = playInlineCommand;
        PlayHomeInlineCommand = playHomeInlineCommand;
    }

    public Channel Channel { get; }

    public ICommand ToggleFavouriteCommand { get; }

    // Comandos del ChannelsViewModel, expuestos aquí porque XamlC no
    // resuelve BindingContext.X desde una plantilla de item.
    public ICommand? ShowInfoCommand { get; }

    public ICommand? PlayInlineCommand { get; }

    // Toque en los carruseles de Películas/Series de Inicio: reproduce
    // en el reproductor de arriba sin abrir la ficha (decisión de
    // David del 2026-12-17). Es un comando aparte del de ficha
    // porque el mismo item en Cine/Series sí abre su ficha.
    public ICommand? PlayHomeInlineCommand { get; }

    public string Title => Channel.Title;

    public string? LogoUrl => Channel.LogoUrl;

    public string? Group => Channel.Group;

    // Variantes del mismo canal en directo cuando la agrupación está
    // activada y este elemento es el representante del grupo (la
    // primera variante). Pauta 78: películas y episodios nunca tienen
    // variantes; la agrupación por variantes es solo de canales.
    // Null cuando no hay agrupación o el grupo tiene una sola variante.
    // El favorito y la EPG del grupo son los del representante. Solo se
    // crean los items de la ventana visible (pauta 70): las variantes
    // de un elemento son las que casaron con la consulta de esa ventana.
    public IReadOnlyList<ChannelItemViewModel>? Variants { get; set; }

    // Etiquetas únicas de las variantes para el popup de elección, en
    // el mismo orden que Variants (las genera AmiIptvParser:
    // ChannelGrouping.VariantLabels). La elección se resuelve por
    // índice, no por título.
    public IReadOnlyList<string>? VariantLabels { get; set; }

    public bool HasMultipleVariants => Variants is { Count: > 1 };

    public bool IsLive => Channel.Kind is ContentKind.Live;

    public string KindLabel => Channel.Kind switch
    {
        ContentKind.Live => "En directo",
        ContentKind.Movie => "Película",
        ContentKind.Episode => "Episodio",
        _ => "En directo",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavouriteStarGlyph))]
    private bool _isFavourite;

    // Estrella de favorito (pauta 57): hueca cuando el canal no está
    // en favoritos y rellena cuando sí. Antes la fila pintaba siempre
    // "★" fijo en el XAML, sin mirar IsFavourite, y no se distinguía
    // qué canales eran favoritos. El color lo pone el XAML con un
    // trigger sobre IsFavourite (acento si es favorito, secundario si
    // no).
    public string FavouriteStarGlyph => IsFavourite ? "★" : "☆";

    // EPG del programa actual, rellenado por ChannelsViewModel al cargar
    // la lista. Sin EPG, CurrentProgrammeTitle queda en null y
    // EpgStatusText explica por qué no hay programa.
    [ObservableProperty]
    private string? _currentProgrammeTitle;

    [ObservableProperty]
    private double _epgProgress;

    [ObservableProperty]
    private bool _hasEpgProgramme;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEpgIcon))]
    private string? _epgIconUrl;

    // Hay imagen del programa EPG (pauta 74): el título del programa
    // se muestra en la fila siempre que haya EPG, haya o no imagen;
    // el marco de la imagen solo sale si la guía trae una.
    public bool HasEpgIcon => !string.IsNullOrWhiteSpace(EpgIconUrl);

    [ObservableProperty]
    private string? _epgStatusText;

    [ObservableProperty]
    private bool _showEpgStatus;

    // Datos del programa actual, para la ficha del canal.
    [ObservableProperty]
    private DateTimeOffset? _currentProgrammeStart;

    [ObservableProperty]
    private DateTimeOffset? _currentProgrammeEnd;

    [ObservableProperty]
    private string? _currentProgrammeDescription;
}
