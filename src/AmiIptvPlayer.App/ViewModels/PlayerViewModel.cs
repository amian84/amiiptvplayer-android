using System.Collections.ObjectModel;
using CommunityToolkit.Maui.Views;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class PlayerViewModel : ObservableObject
{
    public ObservableCollection<ChannelItemViewModel> Playlist { get; } = [];

    [ObservableProperty]
    private ChannelItemViewModel? _currentChannel;

    [ObservableProperty]
    private ChannelItemViewModel? _selectedChannel;

    [ObservableProperty]
    private MediaSource? _currentSource;

    [ObservableProperty]
    private string? _nowPlaying;

    public Task PlayChannelAsync(
        ChannelItemViewModel channel,
        IReadOnlyList<ChannelItemViewModel> playlist,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(playlist);
        cancellationToken.ThrowIfCancellationRequested();

        CurrentChannel = channel;
        CurrentSource = MediaSource.FromUri(channel.Channel.StreamUrl);
        NowPlaying = channel.Title;

        Playlist.Clear();
        foreach (ChannelItemViewModel item in playlist)
        {
            Playlist.Add(item);
        }

        return Task.CompletedTask;
    }

    partial void OnSelectedChannelChanged(ChannelItemViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        SelectedChannel = null;
        _ = PlayChannelAsync(value, Playlist, CancellationToken.None);
    }
}
