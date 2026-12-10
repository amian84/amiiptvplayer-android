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
        ICommand? playInlineCommand = null)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(toggleFavouriteCommand);
        Channel = channel;
        ToggleFavouriteCommand = toggleFavouriteCommand;
        ShowInfoCommand = showInfoCommand;
        PlayInlineCommand = playInlineCommand;
    }

    public Channel Channel { get; }

    public ICommand ToggleFavouriteCommand { get; }

    // Comandos del ChannelsViewModel, expuestos aquí porque XamlC no
    // resuelve BindingContext.X desde una plantilla de item.
    public ICommand? ShowInfoCommand { get; }

    public ICommand? PlayInlineCommand { get; }

    public string Title => Channel.Title;

    public string? LogoUrl => Channel.LogoUrl;

    public string? Group => Channel.Group;

    // Variantes del mismo canal cuando la agrupación está activada y
    // este elemento es el representante del grupo (la primera variante).
    // Null cuando no hay agrupación o el grupo tiene una sola variante.
    // El favorito y la EPG del grupo son los del representante.
    public IReadOnlyList<ChannelItemViewModel>? Variants { get; set; }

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
    private bool _isFavourite;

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
    private string? _epgIconUrl;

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
