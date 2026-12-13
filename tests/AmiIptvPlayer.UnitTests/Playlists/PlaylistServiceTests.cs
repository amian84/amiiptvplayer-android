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

namespace AmiIptvPlayer.UnitTests.Playlists;

public sealed class PlaylistServiceTests
{
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    private static PlaylistCatalog SampleParsed() => TestCatalog.Catalog(TestCatalog.Entry(1, "News One", new Uri("news-one", UriKind.Relative), "https://example.test/news.png", "News", AmiIptvParser.ContentKind.Live, "news.one", null),
            TestCatalog.Entry(2, "Sport One", new Uri("https://example.test/sport-one.m3u8"), null, "Sports", AmiIptvParser.ContentKind.Live, "sport.one", null));

    private static PlaylistService CreateService(IPlaylistLoader loader) =>
        new(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);

    private static IPlaylistLoader LoaderReturning(PlaylistCatalog parsed)
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(parsed);
        loader.LoadFromTextAsync(Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(parsed);
        return loader;
    }

    // El catálogo es el de AmiIptvParser tal cual: las URL relativas
    // de las entradas se resuelven al crear el item de la fila contra
    // la URL de la lista, no al cargar.
    [Fact]
    public async Task Should_ReturnCatalog_When_LoaderSucceeds()
    {
        PlaylistService service = CreateService(LoaderReturning(SampleParsed()));

        Result<PlaylistCatalog> result = await service.LoadAsync(PlaylistUri, PlaylistCatalogOptions.Default, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.EntryCount.Should().Be(2);
        result.Value.Groups().Should().BeEquivalentTo("News", "Sports");
        result.Value.Query(new PlaylistQuery { Kind = AmiIptvParser.ContentKind.Live }).Items
            .Should().OnlyContain(item => item.Entry.Kind == AmiIptvParser.ContentKind.Live);
    }

    [Fact]
    public async Task Should_ReturnFailure_When_LoaderThrowsInvalidPlaylistFormat()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PlaylistCatalog>(new InvalidPlaylistFormatException("Not a playlist")));
        PlaylistService service = CreateService(loader);

        Result<PlaylistCatalog> result = await service.LoadAsync(PlaylistUri, PlaylistCatalogOptions.Default, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.invalid_format");
    }

    [Fact]
    public async Task Should_ReturnDownloadFailure_When_LoaderThrowsHttpRequestException()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PlaylistCatalog>(new HttpRequestException("No network")));
        PlaylistService service = CreateService(loader);

        Result<PlaylistCatalog> result = await service.LoadAsync(PlaylistUri, PlaylistCatalogOptions.Default, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.download_failed");
    }

    [Fact]
    public async Task Should_ReturnFailure_When_PlaylistUrlIsNotAbsolute()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        PlaylistService service = CreateService(loader);

        Result<PlaylistCatalog> result = await service.LoadAsync(new Uri("/playlist.m3u", UriKind.Relative), PlaylistCatalogOptions.Default, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.invalid_url");
        await loader.DidNotReceive().LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ReturnCancelledFailure_When_LoadIsCancelled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PlaylistCatalog>(new OperationCanceledException()));
        PlaylistService service = CreateService(loader);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        Result<PlaylistCatalog> result = await service.LoadAsync(PlaylistUri, PlaylistCatalogOptions.Default, cancelled.Token);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.cancelled");
    }

    [Fact]
    public async Task Should_ReturnDownloadFailure_When_LoadTimesOut()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PlaylistCatalog>(new OperationCanceledException()));
        PlaylistService service = CreateService(loader);

        Result<PlaylistCatalog> result = await service.LoadAsync(PlaylistUri, PlaylistCatalogOptions.Default, CancellationToken.None);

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
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PlaylistCatalog>(new UriFormatException("Bad entry URL.")));
        PlaylistService service = CreateService(loader);

        Result<PlaylistCatalog> result = await service.LoadAsync(PlaylistUri, PlaylistCatalogOptions.Default, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.invalid_format");
    }

    [Fact]
    public async Task Should_LoadPlaylistFromText_When_TextIsValid()
    {
        PlaylistService service = CreateService(LoaderReturning(SampleParsed()));

        Result<PlaylistCatalog> result = await service.LoadFromTextAsync("#EXTM3U", PlaylistCatalogOptions.Default, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.EntryCount.Should().Be(2);
    }

    [Fact]
    public async Task Should_ReturnFailure_When_TextIsNotAPlaylist()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadFromTextAsync(Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PlaylistCatalog>(new InvalidPlaylistFormatException("Not a playlist")));
        PlaylistService service = CreateService(loader);

        Result<PlaylistCatalog> result = await service.LoadFromTextAsync("not a playlist", PlaylistCatalogOptions.Default, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.invalid_format");
    }

    [Fact]
    public async Task Should_ReturnCancelledFailure_When_TextLoadIsCancelled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadFromTextAsync(Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PlaylistCatalog>(new OperationCanceledException()));
        PlaylistService service = CreateService(loader);

        Result<PlaylistCatalog> result = await service.LoadFromTextAsync("#EXTM3U", PlaylistCatalogOptions.Default, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.cancelled");
    }

    [Fact]
    public async Task Should_ReturnDownloadFailure_When_LoaderTimesOut()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PlaylistCatalog>(new TimeoutException()));
        PlaylistService service = CreateService(loader);

        Result<PlaylistCatalog> result = await service.LoadAsync(PlaylistUri, PlaylistCatalogOptions.Default, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("playlist.download_failed");
        result.DomainError.Message.Should().Contain("agotó el tiempo");
    }

    // El mensaje crudo de la excepción puede llevar la URL con
    // credenciales: nunca llega a la UI.
    [Fact]
    public async Task Should_NotLeakExceptionMessage_When_LoaderThrowsWithCredentialsInMessage()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PlaylistCatalog>(
                new InvalidPlaylistFormatException("Bad https://example.com/get.php?username=u&password=secret")));
        PlaylistService service = CreateService(loader);

        Result<PlaylistCatalog> result = await service.LoadAsync(PlaylistUri, PlaylistCatalogOptions.Default, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Message.Should().NotContain("secret");
        result.DomainError.Message.Should().NotContain("username");
    }
}
