using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Persistence;

public sealed class StoresTests : IDisposable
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

    [Fact]
    public async Task Should_ReturnAddedUri_When_UriIsAddedToFavourites()
    {
        var store = new FavouriteStore(new JsonFileStore<List<string>>(PathFor("favourites.json")));
        var uri = new Uri("https://example.test/news-one.m3u8");

        await store.AddAsync(uri, CancellationToken.None);

        (await store.GetAllAsync(CancellationToken.None)).Should().Equal(uri);
    }

    [Fact]
    public async Task Should_RemoveUri_When_UriIsRemovedFromFavourites()
    {
        var store = new FavouriteStore(new JsonFileStore<List<string>>(PathFor("favourites.json")));
        var uri = new Uri("https://example.test/news-one.m3u8");
        await store.AddAsync(uri, CancellationToken.None);

        await store.RemoveAsync(uri, CancellationToken.None);

        (await store.GetAllAsync(CancellationToken.None)).Should().BeEmpty();
    }

    [Fact]
    public async Task Should_SkipCorruptEntries_When_StoredValueIsNotAUri()
    {
        string path = PathFor("favourites.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(path, "[\"not a uri\", \"https://example.test/a.m3u8\"]", TestContext.Current.CancellationToken);
        var store = new FavouriteStore(new JsonFileStore<List<string>>(path));

        IReadOnlyList<Uri> result = await store.GetAllAsync(CancellationToken.None);

        result.Should().Equal(new Uri("https://example.test/a.m3u8"));
    }

    [Fact]
    public async Task Should_ReturnMostRecentFirst_When_UrisAreAddedToHistory()
    {
        var store = new HistoryStore(new JsonFileStore<List<string>>(PathFor("history.json")));
        var first = new Uri("https://example.test/first.m3u8");
        var second = new Uri("https://example.test/second.m3u8");

        await store.AddAsync(first, CancellationToken.None);
        await store.AddAsync(second, CancellationToken.None);

        (await store.GetRecentAsync(CancellationToken.None)).Should().Equal(second, first);
    }

    [Fact]
    public async Task Should_ClearHistory_When_ClearIsInvoked()
    {
        var store = new HistoryStore(new JsonFileStore<List<string>>(PathFor("history.json")));
        await store.AddAsync(new Uri("https://example.test/first.m3u8"), CancellationToken.None);

        await store.ClearAsync(CancellationToken.None);

        (await store.GetRecentAsync(CancellationToken.None)).Should().BeEmpty();
    }

    [Fact]
    public async Task Should_RoundTripThemeChoice_When_ChoiceIsSaved()
    {
        var store = new ThemeStore(new JsonFileStore<ThemeChoice>(PathFor("theme.json")));
        var choice = new ThemeChoice(ThemePreset.Blue, null, false);

        await store.SaveAsync(choice, CancellationToken.None);

        (await store.GetAsync(CancellationToken.None)).Should().Be(choice);
    }

    [Fact]
    public async Task Should_SaveAndReturnPlaylist_When_PlaylistIsSaved()
    {
        var fixedTime = new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
        var store = new SavedPlaylistStore(
            new FixedTimeProvider(fixedTime),
            new JsonFileStore<SavedPlaylistsFile>(PathFor("playlists.json")));
        var playlist = new SavedPlaylist("id", "Test", new Uri("https://example.com/playlist.m3u"), "Agent", 30, null);

        await store.SaveAsync(playlist, CancellationToken.None);

        IReadOnlyList<SavedPlaylist> all = await store.GetAllAsync(CancellationToken.None);
        all.Should().HaveCount(1);
        all[0].LastUpdatedUtc.Should().Be(fixedTime);
        (await store.GetActiveAsync(CancellationToken.None))?.Id.Should().Be("id");
    }

    // Pauta 62: las listas guardadas por versiones anteriores llevan
    // el campo RefreshOnStart en el JSON; ya no existe en el modelo y
    // se ignora al leer, sin perder las listas guardadas.
    [Fact]
    public async Task Should_LoadSavedPlaylists_When_StoredJsonHasRemovedRefreshOnStartField()
    {
        string path = PathFor("playlists.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            path,
            """{"Playlists":[{"Id":"id","Name":"Test","Url":"https://example.com/playlist.m3u","UserAgent":"Agent","TimeoutSeconds":30,"RefreshOnStart":true,"LastUpdatedUtc":null}],"ActiveId":"id"}""",
            TestContext.Current.CancellationToken);
        var store = new SavedPlaylistStore(
            TimeProvider.System,
            new JsonFileStore<SavedPlaylistsFile>(path));

        IReadOnlyList<SavedPlaylist> all = await store.GetAllAsync(CancellationToken.None);

        all.Should().ContainSingle().Which.Name.Should().Be("Test");
        (await store.GetActiveAsync(CancellationToken.None))?.Id.Should().Be("id");
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
