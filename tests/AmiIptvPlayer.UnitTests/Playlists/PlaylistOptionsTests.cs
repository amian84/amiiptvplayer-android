using AmiIptvPlayer.Application.Options;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Playlists;

public sealed class PlaylistOptionsTests
{
    [Fact]
    public void Should_ReturnFailure_When_TimeoutIsBelowFive()
    {
        var options = new PlaylistOptions { DefaultTimeoutSeconds = 4 };

        options.Validate().IsFailure.Should().BeTrue();
        options.Validate().DomainError!.Code.Should().Be("playlist_options.timeout");
    }

    [Fact]
    public void Should_ReturnFailure_When_TimeoutIsAboveThreeHundred()
    {
        var options = new PlaylistOptions { DefaultTimeoutSeconds = 301 };

        options.Validate().IsFailure.Should().BeTrue();
        options.Validate().DomainError!.Code.Should().Be("playlist_options.timeout");
    }

    [Fact]
    public void Should_ReturnFailure_When_UserAgentIsBlank()
    {
        var options = new PlaylistOptions { DefaultUserAgent = "   " };

        options.Validate().IsFailure.Should().BeTrue();
        options.Validate().DomainError!.Code.Should().Be("playlist_options.user_agent");
    }

    [Fact]
    public void Should_ReturnSuccess_When_OptionsAreValid() =>
        PlaylistOptions.Default.Validate().IsSuccess.Should().BeTrue();
}
