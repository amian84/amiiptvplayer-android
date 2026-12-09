namespace AmiIptvPlayer.Domain.Errors;

public static class EpgErrors
{
    public static DomainError NotConfigured =>
        new("epg.not_configured", "No EPG URL is configured.");

    public static DomainError InvalidFormat(string detail) =>
        new("epg.invalid_format", $"The EPG data is not a valid XMLTV document: {detail}");

    public static DomainError DownloadFailed(string detail) =>
        new("epg.download_failed", $"The EPG data could not be downloaded: {detail}");

    public static DomainError InvalidUrl =>
        new("epg.invalid_url", "The EPG URL is not a valid absolute URL.");
}
