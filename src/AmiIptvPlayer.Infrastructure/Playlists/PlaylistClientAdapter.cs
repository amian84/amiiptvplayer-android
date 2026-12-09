using AmiIptvParser;
using AmiIptvPlayer.Application.Ports;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.Infrastructure.Playlists;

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

    public async Task<M3uPlaylist> LoadAsync(Uri playlistUri, string userAgent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlistUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);
        var options = new PlaylistClientOptions(userAgent);
        var client = new PlaylistClient(_httpClient, options, _logger);
        return await client.LoadAsync(playlistUri, cancellationToken);
    }

    public Task<M3uPlaylist> LoadFromTextAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(M3uParser.Parse(text));
    }
}
