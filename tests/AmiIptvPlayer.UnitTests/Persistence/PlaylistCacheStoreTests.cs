using System.Text.Json;
using System.Text.Json.Serialization;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.Persistence;

// Pautas 53 y 67: cada lista guardada queda cacheada en local con su
// fecha de carga, en su propio fichero
// (playlist-cache-<hash de la URL>.json), así cambiar de lista activa
// no descarga nada. La copia única antigua (playlist-cache.json) se
// migra sola a la de su lista. La caché nunca lanza: un fichero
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

    private static readonly Uri OtherPlaylistUri = new("https://example.com/other.m3u");

    private static readonly Playlist SamplePlaylist = new(
        [
            new Channel(1, "News One", new Uri("https://example.test/news-one.m3u8"), null, "News", DomainContentKind.Live, null, null),
            new Channel(2, "Movie One", new Uri("https://example.test/movie-one.mp4"), null, "Movies", DomainContentKind.Movie, null, TimeSpan.FromMinutes(90)),
        ],
        ["News", "Movies"],
        null);

    private static readonly Playlist OtherPlaylist = new(
        [
            new Channel(1, "Other One", new Uri("https://example.test/other-one.m3u8"), null, "Other", DomainContentKind.Live, null, null),
        ],
        ["Other"],
        null);

    private static readonly DateTimeOffset LoadedAt = new(2026, 12, 11, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Should_ReturnNull_When_CacheFileDoesNotExist()
    {
        var store = new PlaylistCacheStore(_directory);

        (await store.GetAsync(PlaylistUri, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Should_RoundTripPlaylist_When_PlaylistIsSaved()
    {
        var store = new PlaylistCacheStore(_directory);
        var cached = CachedPlaylist.For(PlaylistUri, LoadedAt, SamplePlaylist);

        await store.SaveAsync(cached, TestContext.Current.CancellationToken);

        CachedPlaylist? result = await store.GetAsync(PlaylistUri, TestContext.Current.CancellationToken);
        result.Should().NotBeNull();
        result!.LoadedAt.Should().Be(LoadedAt);
        result.Matches(PlaylistUri).Should().BeTrue();
        result.Playlist.Channels.Should().HaveCount(2);
        result.Playlist.Channels[0].Title.Should().Be("News One");
        result.Playlist.Channels[1].Duration.Should().Be(TimeSpan.FromMinutes(90));
        result.Playlist.Groups.Should().Equal("News", "Movies");
    }

    // Pauta 67: cada lista conserva su copia; guardar la de una no
    // pisa la de la otra y cada una se lee por su URL.
    [Fact]
    public async Task Should_KeepACopyPerPlaylist_When_TwoPlaylistsAreSaved()
    {
        var store = new PlaylistCacheStore(_directory);

        await store.SaveAsync(CachedPlaylist.For(PlaylistUri, LoadedAt, SamplePlaylist), TestContext.Current.CancellationToken);
        await store.SaveAsync(CachedPlaylist.For(OtherPlaylistUri, LoadedAt, OtherPlaylist), TestContext.Current.CancellationToken);

        CachedPlaylist? first = await store.GetAsync(PlaylistUri, TestContext.Current.CancellationToken);
        CachedPlaylist? other = await store.GetAsync(OtherPlaylistUri, TestContext.Current.CancellationToken);
        first!.Playlist.Channels.Should().HaveCount(2);
        other!.Playlist.Channels.Should().ContainSingle().Which.Title.Should().Be("Other One");
    }

    // Pauta 67: la copia única anterior (playlist-cache.json) sigue
    // valiendo para su lista y se migra al fichero por lista.
    [Fact]
    public async Task Should_MigrateLegacyCopy_When_LegacyFileIsForThePlaylist()
    {
        Directory.CreateDirectory(_directory);
        await WriteLegacyCopyAsync(CachedPlaylist.For(PlaylistUri, LoadedAt, SamplePlaylist));
        var store = new PlaylistCacheStore(_directory);

        CachedPlaylist? result = await store.GetAsync(PlaylistUri, TestContext.Current.CancellationToken);

        result.Should().NotBeNull();
        result!.Playlist.Channels.Should().HaveCount(2);
        File.Exists(PathFor("playlist-cache.json")).Should().BeFalse();
        Directory.GetFiles(_directory, "playlist-cache-*.json").Should().ContainSingle();

        // Y la copia migrada se sigue leyendo por su lista.
        CachedPlaylist? migrated = await store.GetAsync(PlaylistUri, TestContext.Current.CancellationToken);
        migrated!.Playlist.Channels.Should().HaveCount(2);
    }

    // Pauta 67: la copia única antigua de otra lista no vale para esta
    // y se deja donde está, para migrarla cuando se pida la suya.
    [Fact]
    public async Task Should_NotReturnLegacyCopy_When_LegacyFileIsForAnotherPlaylist()
    {
        Directory.CreateDirectory(_directory);
        await WriteLegacyCopyAsync(CachedPlaylist.For(OtherPlaylistUri, LoadedAt, OtherPlaylist));
        var store = new PlaylistCacheStore(_directory);

        (await store.GetAsync(PlaylistUri, TestContext.Current.CancellationToken)).Should().BeNull();
        File.Exists(PathFor("playlist-cache.json")).Should().BeTrue();

        CachedPlaylist? other = await store.GetAsync(OtherPlaylistUri, TestContext.Current.CancellationToken);
        other!.Playlist.Channels.Should().ContainSingle();
    }

    // Pauta 67: borrar una lista borra su copia, sin tocar la de las
    // demás.
    [Fact]
    public async Task Should_DeleteOnlyItsCopy_When_PlaylistCopyIsDeleted()
    {
        var store = new PlaylistCacheStore(_directory);
        await store.SaveAsync(CachedPlaylist.For(PlaylistUri, LoadedAt, SamplePlaylist), TestContext.Current.CancellationToken);
        await store.SaveAsync(CachedPlaylist.For(OtherPlaylistUri, LoadedAt, OtherPlaylist), TestContext.Current.CancellationToken);

        await store.DeleteAsync(PlaylistUri, TestContext.Current.CancellationToken);

        (await store.GetAsync(PlaylistUri, TestContext.Current.CancellationToken)).Should().BeNull();
        (await store.GetAsync(OtherPlaylistUri, TestContext.Current.CancellationToken)).Should().NotBeNull();
    }

    // Pauta 67: borrar la lista cuya copia aún es la única antigua
    // también borra ese fichero, sin dejarla huérfana.
    [Fact]
    public async Task Should_DeleteLegacyCopy_When_DeletedPlaylistOwnsIt()
    {
        Directory.CreateDirectory(_directory);
        await WriteLegacyCopyAsync(CachedPlaylist.For(PlaylistUri, LoadedAt, SamplePlaylist));
        var store = new PlaylistCacheStore(_directory);

        await store.DeleteAsync(PlaylistUri, TestContext.Current.CancellationToken);

        File.Exists(PathFor("playlist-cache.json")).Should().BeFalse();
        (await store.GetAsync(PlaylistUri, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Should_ReturnNull_When_CacheFileIsCorrupt()
    {
        Directory.CreateDirectory(_directory);
        string path = PathFor($"playlist-cache-{CachedPlaylist.ComputeSourceUrlHash(PlaylistUri).ToLowerInvariant()}.json");
        await File.WriteAllTextAsync(path, "{ no es json", TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(_directory);

        (await store.GetAsync(PlaylistUri, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Should_ReturnNull_When_CacheFileHasWrongShape()
    {
        Directory.CreateDirectory(_directory);
        string path = PathFor($"playlist-cache-{CachedPlaylist.ComputeSourceUrlHash(PlaylistUri).ToLowerInvariant()}.json");
        await File.WriteAllTextAsync(path, "{\"SourceUrlHash\": 42}", TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(_directory);

        (await store.GetAsync(PlaylistUri, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    // Escribe la copia como la guardaban las versiones anteriores a la
    // pauta 67: un solo playlist-cache.json.
    private static readonly JsonSerializerOptions LegacyOptions = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    private async Task WriteLegacyCopyAsync(CachedPlaylist cached)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(cached, LegacyOptions);
        await File.WriteAllBytesAsync(PathFor("playlist-cache.json"), json, TestContext.Current.CancellationToken);
    }
}
