using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Epg;

// Pauta 69: el matching canal -> canal EPG es por lista guardada. El
// matching único anterior (epg-matches.json) se migra solo a la lista
// que lo calculó, que lleva su PlaylistId dentro.
public sealed class EpgMatchStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "AmiIptvPlayerTests", Guid.NewGuid().ToString("N"));

    private static readonly DateTimeOffset LoadedAt = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private EpgMatchStore CreateStore() =>
        new(_directory, new JsonFileStore<EpgMatchFile>(Path.Combine(_directory, "epg-matches.json")));

    private static EpgMatchSet Matches(string playlistId) =>
        new(
            playlistId,
            LoadedAt,
            [new EpgChannelMatch("https://example.test/news-one.m3u8", "news.one")],
            "hash-fuente");

    [Fact]
    public async Task Should_ReturnSavedMatches_When_MatchesWereSavedForThePlaylist()
    {
        EpgMatchStore store = CreateStore();

        await store.SaveAsync(Matches("playlist-1"), CancellationToken.None);

        EpgMatchSet? loaded = await store.GetAsync("playlist-1", CancellationToken.None);
        loaded.Should().NotBeNull();
        loaded!.PlaylistId.Should().Be("playlist-1");
        loaded.EpgLoadedAt.Should().Be(LoadedAt);
        loaded.SourceHash.Should().Be("hash-fuente");
        loaded.Matches.Should().ContainSingle(match =>
            match.StreamUrl == "https://example.test/news-one.m3u8" && match.EpgChannelId == "news.one");
    }

    [Fact]
    public async Task Should_ReturnNull_When_NoMatchesWereSavedForThePlaylist()
    {
        EpgMatchStore store = CreateStore();
        await store.SaveAsync(Matches("playlist-1"), CancellationToken.None);

        (await store.GetAsync("playlist-2", CancellationToken.None)).Should().BeNull();
    }

    // Migración: el matching único anterior vale solo para su lista;
    // al pedirlo esa lista se guarda en su fichero y el único se vacía.
    [Fact]
    public async Task Should_MigrateLegacyMatches_When_LegacyBelongsToThePlaylist()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            Path.Combine(_directory, "epg-matches.json"),
            """{"PlaylistId":"playlist-1","EpgLoadedAt":"2026-12-09T20:00:00+00:00","Matches":[{"StreamUrl":"https://example.test/news-one.m3u8","EpgChannelId":"news.one"}],"SourceHash":"hash-fuente"}""",
            TestContext.Current.CancellationToken);
        EpgMatchStore store = CreateStore();

        (await store.GetAsync("playlist-2", CancellationToken.None)).Should().BeNull();
        EpgMatchSet? migrated = await store.GetAsync("playlist-1", CancellationToken.None);

        migrated.Should().NotBeNull();
        migrated!.Matches.Should().ContainSingle();

        // El único quedó vacío: ya no se migra a ninguna lista y el de
        // la lista se sigue leyendo de su fichero.
        string legacyJson = await File.ReadAllTextAsync(
            Path.Combine(_directory, "epg-matches.json"),
            TestContext.Current.CancellationToken);
        legacyJson.Should().NotContain("news.one");
        (await store.GetAsync("playlist-1", CancellationToken.None)).Should().NotBeNull();
    }

    // Pauta 71: un matching vacío también se guarda y se lee (antes
    // se descartaba y se recalculaba en cada arranque), con su hash
    // de ids de canal.
    [Fact]
    public async Task Should_ReturnEmptyMatches_When_EmptySetWasSaved()
    {
        EpgMatchStore store = CreateStore();
        var empty = new EpgMatchSet("playlist-1", LoadedAt, [], "hash-fuente", "hash-ids");

        await store.SaveAsync(empty, CancellationToken.None);
        EpgMatchSet? loaded = await store.GetAsync("playlist-1", CancellationToken.None);

        loaded.Should().NotBeNull();
        loaded!.Matches.Should().BeEmpty();
        loaded.SourceHash.Should().Be("hash-fuente");
        loaded.ChannelIdsHash.Should().Be("hash-ids");
    }

    [Fact]
    public async Task Should_DeleteOnlyItsMatches_When_PlaylistMatchesAreDeleted()
    {
        EpgMatchStore store = CreateStore();
        await store.SaveAsync(Matches("playlist-1"), CancellationToken.None);
        await store.SaveAsync(Matches("playlist-2"), CancellationToken.None);

        await store.DeleteAsync("playlist-1", CancellationToken.None);

        (await store.GetAsync("playlist-1", CancellationToken.None)).Should().BeNull();
        (await store.GetAsync("playlist-2", CancellationToken.None)).Should().NotBeNull();
    }

    [Fact]
    public async Task Should_ReturnEmptyMatches_When_StoredMatchesAreNull()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            Path.Combine(_directory, "epg-matches.json"),
            """{"PlaylistId":"playlist-1","EpgLoadedAt":"2026-12-09T20:00:00+00:00","Matches":null,"SourceHash":"hash-fuente"}""",
            TestContext.Current.CancellationToken);
        EpgMatchStore store = CreateStore();

        EpgMatchSet? loaded = await store.GetAsync("playlist-1", CancellationToken.None);

        loaded.Should().NotBeNull();
        loaded!.Matches.Should().BeEmpty();
    }
}
