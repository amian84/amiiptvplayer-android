using AmiIptvParser;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using Microsoft.Extensions.Logging;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.Application.Playlists;

public sealed partial class PlaylistService
{
    private readonly IPlaylistLoader _loader;
    private readonly PlaylistOptions _options;
    private readonly ILogger<PlaylistService> _logger;

    public PlaylistService(IPlaylistLoader loader, PlaylistOptions options, ILogger<PlaylistService> logger)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _loader = loader;
        _options = options;
        _logger = logger;
    }

    public Task<Result<Playlist>> LoadAsync(Uri playlistUri, CancellationToken cancellationToken) =>
        LoadCoreAsync(playlistUri, _options.DefaultUserAgent, cancellationToken);

    public Task<Result<Playlist>> LoadSavedAsync(SavedPlaylist playlist, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        return LoadCoreAsync(playlist.Url, playlist.UserAgent, cancellationToken);
    }

    private async Task<Result<Playlist>> LoadCoreAsync(Uri playlistUri, string userAgent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlistUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);

        if (!playlistUri.IsAbsoluteUri)
        {
            return Result.Failure<Playlist>(PlaylistErrors.InvalidUrl);
        }

        try
        {
            M3uPlaylist parsed = await _loader.LoadAsync(playlistUri, userAgent, cancellationToken);
            return Result.Success(Map(parsed, playlistUri));
        }
        catch (PlaylistFormatException ex)
        {
            LogInvalidPlaylist(_logger, playlistUri, ex);
            return Result.Failure<Playlist>(PlaylistErrors.InvalidFormat(ex.Message));
        }
        catch (HttpRequestException ex)
        {
            LogDownloadFailed(_logger, playlistUri, ex);
            return Result.Failure<Playlist>(PlaylistErrors.DownloadFailed(ex.Message));
        }
        catch (OperationCanceledException ex)
        {
            LogLoadCancelled(_logger, playlistUri, ex);
            return cancellationToken.IsCancellationRequested
                ? Result.Failure<Playlist>(PlaylistErrors.Cancelled)
                : Result.Failure<Playlist>(PlaylistErrors.DownloadFailed("The request timed out."));
        }
    }

    public async Task<Result<Playlist>> LoadFromTextAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        try
        {
            M3uPlaylist parsed = await _loader.LoadFromTextAsync(text, cancellationToken);
            return Result.Success(Map(parsed, null));
        }
        catch (PlaylistFormatException ex)
        {
            LogInvalidTextPlaylist(_logger, ex);
            return Result.Failure<Playlist>(PlaylistErrors.InvalidFormat(ex.Message));
        }
        catch (OperationCanceledException ex)
        {
            LogTextLoadCancelled(_logger, ex);
            return Result.Failure<Playlist>(PlaylistErrors.Cancelled);
        }
    }

    private static Playlist Map(M3uPlaylist parsed, Uri? baseUri)
    {
        var channels = parsed.Entries
            .Select(entry => MapEntry(entry, baseUri))
            .ToList();

        var groups = parsed.Entries
            .Groups()
            .ToList();

        string? epgUrl = parsed.HeaderAttributes.TryGetValue("url-tvg", out string? value)
            ? value
            : null;

        return new Playlist(channels, groups, epgUrl);
    }

    private static Channel MapEntry(PlaylistEntry entry, Uri? baseUri)
    {
        Uri streamUrl = entry.Url.IsAbsoluteUri || baseUri is null
            ? entry.Url
            : new Uri(baseUri, entry.Url);

        DomainContentKind kind = entry.Kind switch
        {
            AmiIptvParser.ContentKind.Live => DomainContentKind.Live,
            AmiIptvParser.ContentKind.Movie => DomainContentKind.Movie,
            AmiIptvParser.ContentKind.Episode => DomainContentKind.Episode,
            _ => DomainContentKind.Live,
        };

        return new Channel(
            entry.Number,
            entry.Title,
            streamUrl,
            entry.LogoUrl,
            entry.Group,
            kind,
            entry.TvgId,
            entry.Duration);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Playlist {PlaylistUri} is not a valid M3U playlist")]
    private static partial void LogInvalidPlaylist(ILogger logger, Uri playlistUri, Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Playlist {PlaylistUri} could not be downloaded")]
    private static partial void LogDownloadFailed(ILogger logger, Uri playlistUri, Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Playlist {PlaylistUri} load was cancelled")]
    private static partial void LogLoadCancelled(ILogger logger, Uri playlistUri, Exception exception);

    [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "The provided text is not a valid M3U playlist")]
    private static partial void LogInvalidTextPlaylist(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 5, Level = LogLevel.Warning, Message = "Playlist load from text was cancelled")]
    private static partial void LogTextLoadCancelled(ILogger logger, Exception exception);
}
