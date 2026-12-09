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
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    private static readonly ParsedPlaylist SampleParsed = new(
        [
            new ParsedPlaylistEntry(1, "News One", new Uri("news-one", UriKind.Relative), "https://example.test/news.png", "News", DomainContentKind.Live, "news.one", null),
            new ParsedPlaylistEntry(2, "Sport One", new Uri("https://example.test/sport-one.m3u8"), null, "Sports", DomainContentKind.Live, "sport.one", null),
        ],
        ["News", "Sports"],
        null);

    private static PlaylistService CreateService(IPlaylistLoader loader) =>
        new(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);

    private static IPlaylistLoader LoaderReturning(ParsedPlaylist parsed)
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(parsed);
        loader.LoadFromTextAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(parsed);
        return loader;
    }

    [Fact]
    public async Task Should_ResolveRelativeUrls_When_EntryUrlIsRelative()
    {
        PlaylistService service = CreateService(LoaderReturning(SampleParsed));

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Channels.Should().HaveCount(2);
        result.Value.Channels[0].StreamUrl.Should().Be(new Uri("https://example.com/news-one"));
        result.Value.Channels[1].StreamUrl.Should().Be(new Uri("https://example.test/sport-one.m3u8"));
    }

    [Fact]
    public async Task Should_ReturnLiveChannels_When_EntriesAreLive()
    {
        PlaylistService service = CreateService(LoaderReturning(SampleParsed));

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Channels.Should().OnlyContain(channel => channel.Kind == DomainContentKind.Live);
        result.Value.Groups.Should().BeEquivalentTo("News", "Sports");
    }

    [Fact]
    public async Task Should_ReturnFailure_When_LoaderThrowsInvalidPlaylistFormat()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ParsedPlaylist>(new InvalidPlaylistFormatException("Not a playlist")));
        PlaylistService service = CreateService(loader);

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.invalid_format");
    }

    [Fact]
    public async Task Should_ReturnDownloadFailure_When_LoaderThrowsHttpRequestException()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ParsedPlaylist>(new HttpRequestException("No network")));
        PlaylistService service = CreateService(loader);

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.download_failed");
    }

    [Fact]
    public async Task Should_ReturnFailure_When_PlaylistUrlIsNotAbsolute()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        PlaylistService service = CreateService(loader);

        Result<Playlist> result = await service.LoadAsync(new Uri("/playlist.m3u", UriKind.Relative), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.invalid_url");
        await loader.DidNotReceive().LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ReturnCancelledFailure_When_LoadIsCancelled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ParsedPlaylist>(new OperationCanceledException()));
        PlaylistService service = CreateService(loader);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, cancelled.Token);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.cancelled");
    }

    [Fact]
    public async Task Should_ReturnDownloadFailure_When_LoadTimesOut()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ParsedPlaylist>(new OperationCanceledException()));
        PlaylistService service = CreateService(loader);

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.download_failed");
    }

    [Fact]
    public async Task Should_ReturnInvalidFormat_When_LoaderThrowsUriFormat()
    {
        // The parser throws UriFormatException on a playlist whose entry URL
        // cannot even be parsed; the load must fail as invalid format
        // instead of letting the exception escape (RC-05). A relative entry
        // URL on its own is not malformed: it is resolved against the
        // playlist URL, so it cannot exercise this path.
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ParsedPlaylist>(new UriFormatException("Bad entry URL.")));
        PlaylistService service = CreateService(loader);

        Result<Playlist> result = await service.LoadAsync(PlaylistUri, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.invalid_format");
    }

    [Fact]
    public async Task Should_LoadPlaylistFromText_When_TextIsValid()
    {
        PlaylistService service = CreateService(LoaderReturning(SampleParsed));

        Result<Playlist> result = await service.LoadFromTextAsync("#EXTM3U", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Channels.Should().HaveCount(2);
        result.Value.Channels[0].StreamUrl.Should().Be(new Uri("news-one", UriKind.Relative));
    }

    [Fact]
    public async Task Should_ReturnFailure_When_TextIsNotAPlaylist()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadFromTextAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ParsedPlaylist>(new InvalidPlaylistFormatException("Not a playlist")));
        PlaylistService service = CreateService(loader);

        Result<Playlist> result = await service.LoadFromTextAsync("not a playlist", CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.invalid_format");
    }

    [Fact]
    public async Task Should_ReturnCancelledFailure_When_TextLoadIsCancelled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadFromTextAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ParsedPlaylist>(new OperationCanceledException()));
        PlaylistService service = CreateService(loader);

        Result<Playlist> result = await service.LoadFromTextAsync("#EXTM3U", CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.cancelled");
    }
}
