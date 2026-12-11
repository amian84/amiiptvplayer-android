using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.Persistence;

// Pauta 53: la lista activa queda cacheada en local con su fecha de
// carga (playlist-cache.json). La caché nunca lanza: un fichero
// corrupto o ilegible solo significa que hay que descargar de nuevo.
public sealed class PlaylistCacheStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "AmiIptvPlayerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private string PathFor(string fileName) => Path.Combine(_directory, fileName);

    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    private static readonly Playlist SamplePlaylist = new(
        [
            new Channel(1, "News One", new Uri("https://example.test/news-one.m3u8"), null, "News", DomainContentKind.Live, null, null),
            new Channel(2, "Movie One", new Uri("https://example.test/movie-one.mp4"), null, "Movies", DomainContentKind.Movie, null, TimeSpan.FromMinutes(90)),
        ],
        ["News", "Movies"],
        null);

    private static readonly DateTimeOffset LoadedAt = new(2026, 12, 11, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Should_ReturnNull_When_CacheFileDoesNotExist()
    {
        var store = new PlaylistCacheStore(PathFor("playlist-cache.json"));

        (await store.GetAsync(TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Should_RoundTripPlaylist_When_PlaylistIsSaved()
    {
        var store = new PlaylistCacheStore(PathFor("playlist-cache.json"));
        var cached = CachedPlaylist.For(PlaylistUri, LoadedAt, SamplePlaylist);

        await store.SaveAsync(cached, TestContext.Current.CancellationToken);

        CachedPlaylist? result = await store.GetAsync(TestContext.Current.CancellationToken);
        result.Should().NotBeNull();
        result!.LoadedAt.Should().Be(LoadedAt);
        result.Matches(PlaylistUri).Should().BeTrue();
        result.Playlist.Channels.Should().HaveCount(2);
        result.Playlist.Channels[0].Title.Should().Be("News One");
        result.Playlist.Channels[1].Duration.Should().Be(TimeSpan.FromMinutes(90));
        result.Playlist.Groups.Should().Equal("News", "Movies");
    }

    [Fact]
    public async Task Should_ReturnNull_When_CacheFileIsCorrupt()
    {
        string path = PathFor("playlist-cache.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(path, "{ no es json", TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(path);

        (await store.GetAsync(TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Should_ReturnNull_When_CacheFileHasWrongShape()
    {
        string path = PathFor("playlist-cache.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(path, "{\"SourceUrlHash\": 42}", TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(path);

        (await store.GetAsync(TestContext.Current.CancellationToken)).Should().BeNull();
    }
}
