using AmiIptvParser;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using Microsoft.Extensions.Logging;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.Infrastructure.Playlists;

// Maps the AmiIptvParser model to domain types. Application only ever sees
// ParsedPlaylist, so swapping the parser library only touches this adapter.
public sealed class PlaylistClientAdapter : IPlaylistLoader
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<PlaylistClient> _logger;

    public PlaylistClientAdapter(HttpClient httpClient, ILogger<PlaylistClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(logger);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<ParsedPlaylist> LoadAsync(Uri playlistUri, string userAgent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlistUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);
        var options = new PlaylistClientOptions(userAgent);
        var client = new PlaylistClient(_httpClient, options, _logger);
        try
        {
            M3uPlaylist parsed = await client.LoadAsync(playlistUri, cancellationToken);
            return Map(parsed);
        }
        catch (PlaylistFormatException ex)
        {
            throw new InvalidPlaylistFormatException(ex.Message, ex);
        }
    }

    public Task<ParsedPlaylist> LoadFromTextAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return Task.FromResult(Map(M3uParser.Parse(text)));
        }
        catch (PlaylistFormatException ex)
        {
            throw new InvalidPlaylistFormatException(ex.Message, ex);
        }
    }

    private static ParsedPlaylist Map(M3uPlaylist parsed)
    {
        var entries = parsed.Entries
            .Select(MapEntry)
            .ToList();

        var groups = parsed.Entries
            .Groups()
            .ToList();

        string? epgUrl = parsed.HeaderAttributes.TryGetValue("url-tvg", out string? value)
            ? value
            : null;

        return new ParsedPlaylist(entries, groups, epgUrl);
    }

    private static ParsedPlaylistEntry MapEntry(PlaylistEntry entry) =>
        new(
            entry.Number,
            entry.Title,
            entry.Url,
            entry.LogoUrl,
            entry.Group,
            MapKind(entry.Kind),
            entry.TvgId,
            entry.Duration);

    private static DomainContentKind MapKind(AmiIptvParser.ContentKind kind) =>
        kind switch
        {
            AmiIptvParser.ContentKind.Live => DomainContentKind.Live,
            AmiIptvParser.ContentKind.Movie => DomainContentKind.Movie,
            AmiIptvParser.ContentKind.Episode => DomainContentKind.Episode,
            _ => DomainContentKind.Live,
        };
}
