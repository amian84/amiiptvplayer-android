using AmiIptvParser;

namespace AmiIptvPlayer.Application.Ports;

public interface IPlaylistLoader
{
    Task<M3uPlaylist> LoadAsync(Uri playlistUri, string userAgent, CancellationToken cancellationToken);

    Task<M3uPlaylist> LoadFromTextAsync(string text, CancellationToken cancellationToken);
}
