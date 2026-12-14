using AmiIptvParser;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Persistence;

// Pautas 53, 67 y 70: cada lista guardada queda cacheada en local con
// su fecha de carga, en su propio fichero
// (playlist-cache-<hash de la URL>.json) con el JSON que exporta el
// catálogo de AmiIptvParser 1.1.0, así cambiar de lista activa no
// descarga nada. La copia en el formato propio anterior (por lista o
// la única antigua playlist-cache.json) se migra sola al formato de
// la librería sin perder la copia ni redescargar. La caché nunca
// lanza: un fichero corrupto o ilegible solo significa que hay que
// descargar de nuevo.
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

    private static readonly DateTimeOffset LoadedAt = new(2026, 12, 11, 6, 0, 0, TimeSpan.Zero);

    private static PlaylistCatalog SampleCatalog() =>
        TestCatalog.Catalog(
            PlaylistCatalogOptions.Default,
            LoadedAt,
            TestCatalog.Entry(1, "News One", new Uri("https://example.test/news-one.m3u8"), null, "News", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "Movie One", new Uri("https://example.test/movie-one.mp4"), null, "Movies", AmiIptvParser.ContentKind.Movie, null, TimeSpan.FromMinutes(90)));

    private static PlaylistCatalog OtherCatalog() =>
        TestCatalog.Catalog(
            PlaylistCatalogOptions.Default,
            LoadedAt,
            TestCatalog.Entry(1, "Other One", new Uri("https://example.test/other-one.m3u8"), null, "Other", AmiIptvParser.ContentKind.Live, null, null));

    private static Task<PlaylistCatalog?> GetAsync(PlaylistCacheStore store, Uri uri) =>
        store.GetAsync(uri, PlaylistCatalogOptions.Default, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Should_ReturnNull_When_CacheFileDoesNotExist()
    {
        var store = new PlaylistCacheStore(_directory);

        (await GetAsync(store, PlaylistUri)).Should().BeNull();
    }

    [Fact]
    public async Task Should_RoundTripCatalog_When_CatalogIsSaved()
    {
        var store = new PlaylistCacheStore(_directory);

        await store.SaveAsync(PlaylistUri, SampleCatalog(), TestContext.Current.CancellationToken);

        PlaylistCatalog? result = await GetAsync(store, PlaylistUri);
        result.Should().NotBeNull();
        result!.LoadedAt.Should().Be(LoadedAt);
        result.EntryCount.Should().Be(2);
        result.Playlist.Entries[0].Title.Should().Be("News One");
        result.Playlist.Entries[1].Duration.Should().Be(TimeSpan.FromMinutes(90));
        result.Groups().Should().Equal("News", "Movies");
    }

    // Pauta 67: cada lista conserva su copia; guardar la de una no
    // pisa la de la otra y cada una se lee por su URL.
    [Fact]
    public async Task Should_KeepACopyPerPlaylist_When_TwoPlaylistsAreSaved()
    {
        var store = new PlaylistCacheStore(_directory);

        await store.SaveAsync(PlaylistUri, SampleCatalog(), TestContext.Current.CancellationToken);
        await store.SaveAsync(OtherPlaylistUri, OtherCatalog(), TestContext.Current.CancellationToken);

        PlaylistCatalog? first = await GetAsync(store, PlaylistUri);
        PlaylistCatalog? other = await GetAsync(store, OtherPlaylistUri);
        first!.EntryCount.Should().Be(2);
        other!.Playlist.Entries.Should().ContainSingle().Which.Title.Should().Be("Other One");
    }

    // El contador de Ajustes sale de los metadatos, sin cargar el
    // catálogo entero (pauta 70).
    [Fact]
    public async Task Should_ReturnEntryCountFromMetadata_When_CopyIsSaved()
    {
        var store = new PlaylistCacheStore(_directory);
        await store.SaveAsync(PlaylistUri, SampleCatalog(), TestContext.Current.CancellationToken);

        (await store.GetEntryCountAsync(PlaylistUri, TestContext.Current.CancellationToken)).Should().Be(2);
        (await store.GetEntryCountAsync(OtherPlaylistUri, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    // Migración: la copia por lista en el formato propio anterior al
    // motor común se convierte al JSON de la librería con su fecha
    // original, sin redescargar.
    [Fact]
    public async Task Should_MigrateLegacyPerPlaylistCopy_When_CopyIsInOldFormat()
    {
        Directory.CreateDirectory(_directory);
        string path = PathFor($"playlist-cache-{SourceUrlHash.Compute(PlaylistUri).ToLowerInvariant()}.json");
        await File.WriteAllTextAsync(path, LegacyJson(PlaylistUri), TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(_directory);

        PlaylistCatalog? result = await GetAsync(store, PlaylistUri);

        result.Should().NotBeNull();
        result!.LoadedAt.Should().Be(LoadedAt);
        result.EntryCount.Should().Be(2);
        result.Playlist.Entries[1].Kind.Should().Be(AmiIptvParser.ContentKind.Movie);
        result.Playlist.Entries[1].Duration.Should().Be(TimeSpan.FromMinutes(90));

        // Y el fichero ya queda en el formato de la librería, con sus
        // metadatos para el contador.
        (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).Should().Contain("\"version\"");
        (await store.GetEntryCountAsync(PlaylistUri, TestContext.Current.CancellationToken)).Should().Be(2);
    }

    // Pauta 67: la copia única anterior (playlist-cache.json) sigue
    // valiendo para su lista y se migra al fichero por lista.
    [Fact]
    public async Task Should_MigrateLegacyCopy_When_LegacyFileIsForThePlaylist()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(PathFor("playlist-cache.json"), LegacyJson(PlaylistUri), TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(_directory);

        PlaylistCatalog? result = await GetAsync(store, PlaylistUri);

        result.Should().NotBeNull();
        result!.EntryCount.Should().Be(2);
        File.Exists(PathFor("playlist-cache.json")).Should().BeFalse();

        // Y la copia migrada se sigue leyendo por su lista.
        PlaylistCatalog? migrated = await GetAsync(store, PlaylistUri);
        migrated!.EntryCount.Should().Be(2);
    }

    // Pauta 67: la copia única antigua de otra lista no vale para esta
    // y se deja donde está, para migrarla cuando se pida la suya.
    [Fact]
    public async Task Should_NotReturnLegacyCopy_When_LegacyFileIsForAnotherPlaylist()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(PathFor("playlist-cache.json"), LegacyJson(OtherPlaylistUri), TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(_directory);

        (await GetAsync(store, PlaylistUri)).Should().BeNull();
        File.Exists(PathFor("playlist-cache.json")).Should().BeTrue();

        PlaylistCatalog? other = await GetAsync(store, OtherPlaylistUri);
        other!.EntryCount.Should().Be(2);
    }

    // Pauta 67: borrar una lista borra su copia y sus metadatos, sin
    // tocar la de las demás.
    [Fact]
    public async Task Should_DeleteOnlyItsCopy_When_PlaylistCopyIsDeleted()
    {
        var store = new PlaylistCacheStore(_directory);
        await store.SaveAsync(PlaylistUri, SampleCatalog(), TestContext.Current.CancellationToken);
        await store.SaveAsync(OtherPlaylistUri, OtherCatalog(), TestContext.Current.CancellationToken);

        await store.DeleteAsync(PlaylistUri, TestContext.Current.CancellationToken);

        (await GetAsync(store, PlaylistUri)).Should().BeNull();
        (await store.GetEntryCountAsync(PlaylistUri, TestContext.Current.CancellationToken)).Should().BeNull();
        (await GetAsync(store, OtherPlaylistUri)).Should().NotBeNull();
    }

    // Pauta 67: borrar la lista cuya copia aún es la única antigua
    // también borra ese fichero, sin dejarla huérfana.
    [Fact]
    public async Task Should_DeleteLegacyCopy_When_DeletedPlaylistOwnsIt()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(PathFor("playlist-cache.json"), LegacyJson(PlaylistUri), TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(_directory);

        await store.DeleteAsync(PlaylistUri, TestContext.Current.CancellationToken);

        File.Exists(PathFor("playlist-cache.json")).Should().BeFalse();
        (await GetAsync(store, PlaylistUri)).Should().BeNull();
    }

    [Fact]
    public async Task Should_ReturnNull_When_CacheFileIsCorrupt()
    {
        Directory.CreateDirectory(_directory);
        string path = PathFor($"playlist-cache-{SourceUrlHash.Compute(PlaylistUri).ToLowerInvariant()}.json");
        await File.WriteAllTextAsync(path, "{ no es json", TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(_directory);

        (await GetAsync(store, PlaylistUri)).Should().BeNull();
    }

    [Fact]
    public async Task Should_ReturnNull_When_CacheFileHasWrongShape()
    {
        Directory.CreateDirectory(_directory);
        string path = PathFor($"playlist-cache-{SourceUrlHash.Compute(PlaylistUri).ToLowerInvariant()}.json");
        await File.WriteAllTextAsync(path, "{\"SourceUrlHash\": 42}", TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(_directory);

        (await GetAsync(store, PlaylistUri)).Should().BeNull();
    }


    // Legacy con forma corrupta (canales nulos): no hay copia y no
    // lanza.
    [Fact]
    public async Task Should_ReturnNull_When_LegacyCopyHasNullChannels()
    {
        Directory.CreateDirectory(_directory);
        string hash = SourceUrlHash.Compute(PlaylistUri);
        await File.WriteAllTextAsync(
            PathFor("playlist-cache.json"),
            "{\"SourceUrlHash\":\"" + hash + "\",\"LoadedAt\":\"2026-12-11T06:00:00+00:00\",\"Playlist\":{\"Channels\":null,\"Groups\":[],\"EpgUrl\":null}}",
            TestContext.Current.CancellationToken);
        var store = new PlaylistCacheStore(_directory);

        (await GetAsync(store, PlaylistUri)).Should().BeNull();
    }

    // La copia tal como la guardaba la app antes del motor común:
    // hash de la URL, fecha y la lista con sus canales en PascalCase.
    private static string LegacyJson(Uri uri) =>
        "{\"SourceUrlHash\":\"" + SourceUrlHash.Compute(uri)
        + "\",\"LoadedAt\":\"2026-12-11T06:00:00+00:00\",\"Playlist\":{\"Channels\":[{\"Number\":1,\"Title\":\"News One\",\"StreamUrl\":\"https://example.test/news-one.m3u8\",\"LogoUrl\":null,\"Group\":\"News\",\"Kind\":\"Live\",\"TvgId\":null,\"Duration\":null},{\"Number\":2,\"Title\":\"Movie One\",\"StreamUrl\":\"https://example.test/movie-one.mp4\",\"LogoUrl\":null,\"Group\":\"Movies\",\"Kind\":\"Movie\",\"TvgId\":null,\"Duration\":\"01:30:00\"}],\"Groups\":[\"News\",\"Movies\"],\"EpgUrl\":null}}";
}
