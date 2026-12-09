namespace AmiIptvPlayer.Domain.Errors;

public static class PlaylistErrors
{
    public static DomainError InvalidFormat(string detail) =>
        new("playlist.invalid_format", $"The playlist is not a valid M3U playlist: {detail}");

    public static DomainError DownloadFailed(string detail) =>
        new("playlist.download_failed", $"The playlist could not be downloaded: {detail}");

    public static DomainError InvalidUrl =>
        new("playlist.invalid_url", "The playlist URL is not a valid absolute URL.");

    public static DomainError Cancelled =>
        new("playlist.cancelled", "The playlist load was cancelled.");
}
