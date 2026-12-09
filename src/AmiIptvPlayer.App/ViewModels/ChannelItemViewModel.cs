using System.Windows.Input;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class ChannelItemViewModel : ObservableObject
{
    public ChannelItemViewModel(Channel channel, ICommand toggleFavouriteCommand)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(toggleFavouriteCommand);
        Channel = channel;
        ToggleFavouriteCommand = toggleFavouriteCommand;
    }

    public Channel Channel { get; }

    public ICommand ToggleFavouriteCommand { get; }

    public string Title => Channel.Title;

    public string? LogoUrl => Channel.LogoUrl;

    public string? Group => Channel.Group;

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
}
