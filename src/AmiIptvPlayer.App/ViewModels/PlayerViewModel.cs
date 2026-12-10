using CommunityToolkit.Maui.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// Reproductor a pantalla completa: reproduce un único canal, sin lista de
// canales (esa vista no existe: al tocar un canal se abre directamente aquí).
public sealed partial class PlayerViewModel : ObservableObject
{
    private readonly ILogger<PlayerViewModel> _logger;

    public PlayerViewModel(ILogger<PlayerViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    [ObservableProperty]
    private ChannelItemViewModel? _currentChannel;

    [ObservableProperty]
    private MediaSource? _currentSource;

    [ObservableProperty]
    private string? _nowPlaying;

    [ObservableProperty]
    private string? _errorMessage;

    public Task PlayChannelAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            CurrentChannel = channel;
            CurrentSource = MediaSource.FromUri(channel.Channel.StreamUrl);
            NowPlaying = channel.Title;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The channel could not be played.";
            LogPlayChannelFailed(ex);
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to play the selected channel.")]
    private partial void LogPlayChannelFailed(Exception exception);
}
