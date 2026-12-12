using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Epg;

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

    [Fact]
    public async Task Should_ReturnSavedMatches_When_MatchesWereSaved()
    {
        var store = new EpgMatchStore(new JsonFileStore<EpgMatchFile>(Path.Combine(_directory, "epg-matches.json")));
        var saved = new EpgMatchSet(
            "playlist-1",
            LoadedAt,
            [new EpgChannelMatch("https://example.test/news-one.m3u8", "news.one")],
            "hash-fuente");

        await store.SaveAsync(saved, CancellationToken.None);

        EpgMatchSet? loaded = await store.GetAsync(CancellationToken.None);
        loaded.Should().NotBeNull();
        loaded!.PlaylistId.Should().Be("playlist-1");
        loaded.EpgLoadedAt.Should().Be(LoadedAt);
        loaded.SourceHash.Should().Be("hash-fuente");
        loaded.Matches.Should().ContainSingle(match =>
            match.StreamUrl == "https://example.test/news-one.m3u8" && match.EpgChannelId == "news.one");
    }

    [Fact]
    public async Task Should_ReturnNull_When_NoMatchesWereSaved()
    {
        var store = new EpgMatchStore(new JsonFileStore<EpgMatchFile>(Path.Combine(_directory, "epg-matches.json")));

        (await store.GetAsync(CancellationToken.None)).Should().BeNull();
    }
}
