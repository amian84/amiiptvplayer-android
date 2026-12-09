using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

public interface IPlaylistLoader
{
    Task<ParsedPlaylist> LoadAsync(Uri playlistUri, string userAgent, CancellationToken cancellationToken);

    Task<ParsedPlaylist> LoadFromTextAsync(string text, CancellationToken cancellationToken);
}
