using AmiIptvParser;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.Playlists;

public sealed class PlaylistServiceTests
{
    private const string SampleM3U = """
        #EXTM3U
        #EXTINF:-1 tvg-id="news.one" tvg-logo="https://example.test/news.png" group-title="News",News One
        news-one
        #EXTINF:-1 tvg-id="sport.one" group-title="Sports",Sport One
        https://example.test/sport-one.m3u8
        """;

    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    [Fact]
    public async Task Should_ResolveRelativeUrls_When_EntryUrlIsRelative()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(M3uParser.Parse(SampleM3U));
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Channels.Should().HaveCount(2);
        result.Value.Channels[0].StreamUrl.Should().Be(new Uri("https://example.com/news-one"));
        result.Value.Channels[1].StreamUrl.Should().Be(new Uri("https://example.test/sport-one.m3u8"));
    }

    [Fact]
    public async Task Should_ReturnLiveChannels_When_EntriesAreLive()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(M3uParser.Parse(SampleM3U));
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Channels.Should().OnlyContain(channel => channel.Kind == DomainContentKind.Live);
        result.Value.Groups.Should().BeEquivalentTo("News", "Sports");
    }

    [Fact]
    public async Task Should_ReturnFailure_When_LoaderThrowsPlaylistFormatException()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<M3uPlaylist>(new PlaylistFormatException("Not a playlist")));
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.invalid_format");
    }

    [Fact]
    public async Task Should_ReturnDownloadFailure_When_LoaderThrowsHttpRequestException()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<M3uPlaylist>(new HttpRequestException("No network")));
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.download_failed");
    }

    [Fact]
    public async Task Should_ReturnFailure_When_PlaylistUrlIsNotAbsolute()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);

        Result<Playlist> result = await service.LoadAsync(new Uri("/playlist.m3u", UriKind.Relative), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.invalid_url");
        await loader.DidNotReceive().LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
