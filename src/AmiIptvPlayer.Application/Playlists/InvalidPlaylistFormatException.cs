namespace AmiIptvPlayer.Application.Playlists;

// Thrown by IPlaylistLoader implementations when the downloaded or provided
// text is not a usable M3U playlist. PlaylistService maps it to a
// PlaylistErrors.InvalidFormat failure, so Application never depends on the
// parser library's own exception type.
public sealed class InvalidPlaylistFormatException : Exception
{
    public InvalidPlaylistFormatException(string message)
        : base(message)
    {
    }

    public InvalidPlaylistFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
