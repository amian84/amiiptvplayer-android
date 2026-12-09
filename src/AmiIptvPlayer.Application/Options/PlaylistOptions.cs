using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Results;

namespace AmiIptvPlayer.Application.Options;

public sealed class PlaylistOptions
{
    public const string SectionName = "Playlist";

    public string DefaultUserAgent { get; init; } = "AmiIptvPlayer/1.0 (Android)";

    public int DefaultTimeoutSeconds { get; init; } = 30;

    public bool RefreshOnStart { get; init; } = true;

    public static PlaylistOptions Default { get; } = new();

    public Result Validate()
    {
        if (string.IsNullOrWhiteSpace(DefaultUserAgent))
        {
            return Result.Failure(new DomainError("playlist_options.user_agent", "The default user agent must not be blank."));
        }

        return DefaultTimeoutSeconds is < 5 or > 300
            ? Result.Failure(new DomainError("playlist_options.timeout", "The default timeout must be between 5 and 300 seconds."))
            : Result.Success();
    }
}
