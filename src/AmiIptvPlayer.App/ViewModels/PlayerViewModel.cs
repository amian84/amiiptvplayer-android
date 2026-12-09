using System.Collections.ObjectModel;
using AmiIptvPlayer.App.Services;
using CommunityToolkit.Maui.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class PlayerViewModel : ObservableObject
{
    private readonly ILogger<PlayerViewModel> _logger;

    public PlayerViewModel(ILogger<PlayerViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public ObservableCollection<ChannelItemViewModel> Playlist { get; } = [];

    [ObservableProperty]
    private ChannelItemViewModel? _currentChannel;

    [ObservableProperty]
    private ChannelItemViewModel? _selectedChannel;

    [ObservableProperty]
    private MediaSource? _currentSource;

    [ObservableProperty]
    private string? _nowPlaying;

    [ObservableProperty]
    private string? _errorMessage;

    public Task PlayChannelAsync(
        ChannelItemViewModel channel,
        IReadOnlyList<ChannelItemViewModel> playlist,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(playlist);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            CurrentChannel = channel;
            CurrentSource = MediaSource.FromUri(channel.Channel.StreamUrl);
            NowPlaying = channel.Title;

            Playlist.Clear();
            foreach (ChannelItemViewModel item in playlist)
            {
                Playlist.Add(item);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The channel could not be played.";
            LogPlayChannelFailed(ex);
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
        _ = SafeFireAndForget.RunAsync(
            PlayChannelAsync(value, Playlist, CancellationToken.None),
            _logger,
            _ => ErrorMessage = "The channel could not be played.");
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to play the selected channel.")]
    private partial void LogPlayChannelFailed(Exception exception);
}
