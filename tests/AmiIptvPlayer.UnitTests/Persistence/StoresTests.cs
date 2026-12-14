using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using NSubstitute;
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
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero)),
            new JsonFileStore<SavedPlaylistsFile>(path));

        IReadOnlyList<SavedPlaylist> all = await store.GetAllAsync(CancellationToken.None);

        all.Should().ContainSingle().Which.Name.Should().Be("Test");
        (await store.GetActiveAsync(CancellationToken.None))?.Id.Should().Be("id");
    }

    // Pauta 69: la configuración EPG global anterior (modo en
    // preferencias y URL custom en epg-url.json) pasa a ser la de la
    // lista activa sin perderla; el resto quedan en «por defecto» y la
    // migración se persiste en playlists.json.
    [Fact]
    public async Task Should_MigrateGlobalEpgConfigToActivePlaylist_When_PlaylistsHaveNoEpgConfig()
    {
        string path = PathFor("playlists.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            path,
            """{"Playlists":[{"Id":"una","Name":"Una","Url":"https://example.com/una.m3u","UserAgent":"Agent","TimeoutSeconds":30,"LastUpdatedUtc":null},{"Id":"otra","Name":"Otra","Url":"https://example.com/otra.m3u","UserAgent":"Agent","TimeoutSeconds":30,"LastUpdatedUtc":null}],"ActiveId":"otra"}""",
            TestContext.Current.CancellationToken);
        IAppSettingsStore legacySettings = Substitute.For<IAppSettingsStore>();
        legacySettings.GetEpgSourceModeAsync(Arg.Any<CancellationToken>()).Returns(EpgSourceMode.Custom);
        var legacyUrlStore = new JsonFileStore<string>(PathFor("epg-url.json"));
        await legacyUrlStore.WriteAsync("https://example.test/epg.xml", CancellationToken.None);
        var store = new SavedPlaylistStore(
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero)),
            new JsonFileStore<SavedPlaylistsFile>(path),
            legacySettings,
            legacyUrlStore);

        IReadOnlyList<SavedPlaylist> all = await store.GetAllAsync(CancellationToken.None);

        SavedPlaylist active = all.Single(playlist => playlist.Id == "otra");
        active.EpgMode.Should().Be(EpgSourceMode.Custom);
        active.EpgCustomUrl.Should().Be("https://example.test/epg.xml");
        SavedPlaylist other = all.Single(playlist => playlist.Id == "una");
        other.EpgMode.Should().Be(EpgSourceMode.Default);
        other.EpgCustomUrl.Should().BeNull();

        // Persistida: una lectura nueva ya trae la configuración sin
        // volver a migrar.
        var reread = new SavedPlaylistStore(
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero)),
            new JsonFileStore<SavedPlaylistsFile>(path));
        (await reread.GetActiveAsync(CancellationToken.None))!.EpgMode.Should().Be(EpgSourceMode.Custom);
    }

    // Sin lista activa, la configuración global pasa a la primera.
    [Fact]
    public async Task Should_MigrateGlobalEpgConfigToFirstPlaylist_When_NoPlaylistIsActive()
    {
        string path = PathFor("playlists.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            path,
            """{"Playlists":[{"Id":"una","Name":"Una","Url":"https://example.com/una.m3u","UserAgent":"Agent","TimeoutSeconds":30,"LastUpdatedUtc":null}],"ActiveId":null}""",
            TestContext.Current.CancellationToken);
        IAppSettingsStore legacySettings = Substitute.For<IAppSettingsStore>();
        legacySettings.GetEpgSourceModeAsync(Arg.Any<CancellationToken>()).Returns(EpgSourceMode.Custom);
        var store = new SavedPlaylistStore(
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero)),
            new JsonFileStore<SavedPlaylistsFile>(path),
            legacySettings,
            new JsonFileStore<string>(PathFor("epg-url.json")));

        IReadOnlyList<SavedPlaylist> all = await store.GetAllAsync(CancellationToken.None);

        all.Should().ContainSingle().Which.EpgMode.Should().Be(EpgSourceMode.Custom);
    }

    // Las listas que ya traen su configuración de EPG no se tocan.
    [Fact]
    public async Task Should_NotTouchEpgConfig_When_PlaylistsAlreadyHaveIt()
    {
        string path = PathFor("playlists.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            path,
            """{"Playlists":[{"Id":"una","Name":"Una","Url":"https://example.com/una.m3u","UserAgent":"Agent","TimeoutSeconds":30,"LastUpdatedUtc":null,"EpgMode":"Custom","EpgCustomUrl":"https://example.test/suya.xml"}],"ActiveId":"una"}""",
            TestContext.Current.CancellationToken);
        IAppSettingsStore legacySettings = Substitute.For<IAppSettingsStore>();
        legacySettings.GetEpgSourceModeAsync(Arg.Any<CancellationToken>()).Returns(EpgSourceMode.Default);
        var store = new SavedPlaylistStore(
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero)),
            new JsonFileStore<SavedPlaylistsFile>(path),
            legacySettings,
            new JsonFileStore<string>(PathFor("epg-url.json")));

        SavedPlaylist? active = await store.GetActiveAsync(CancellationToken.None);

        active!.EpgMode.Should().Be(EpgSourceMode.Custom);
        active.EpgCustomUrl.Should().Be("https://example.test/suya.xml");
    }


    // ActiveId colgante (lista borrada): la configuración global
    // pasa a la primera lista, no se pierde.
    [Fact]
    public async Task Should_MigrateGlobalEpgConfigToFirstPlaylist_When_ActiveIdIsDangling()
    {
        string path = PathFor("playlists.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            path,
            """{"Playlists":[{"Id":"una","Name":"Una","Url":"https://example.com/una.m3u","UserAgent":"Agent","TimeoutSeconds":30,"LastUpdatedUtc":null}],"ActiveId":"borrada"}""",
            TestContext.Current.CancellationToken);
        IAppSettingsStore legacySettings = Substitute.For<IAppSettingsStore>();
        legacySettings.GetEpgSourceModeAsync(Arg.Any<CancellationToken>()).Returns(EpgSourceMode.Custom);
        var store = new SavedPlaylistStore(
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero)),
            new JsonFileStore<SavedPlaylistsFile>(path),
            legacySettings,
            new JsonFileStore<string>(PathFor("epg-url.json")));

        IReadOnlyList<SavedPlaylist> all = await store.GetAllAsync(CancellationToken.None);

        all.Should().ContainSingle().Which.EpgMode.Should().Be(EpgSourceMode.Custom);
    }

    [Fact]
    public async Task Should_ReturnEmpty_When_StoredPlaylistsCollectionIsNull()
    {
        string path = PathFor("playlists.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            path,
            """{"Playlists":null,"ActiveId":null}""",
            TestContext.Current.CancellationToken);
        var store = new SavedPlaylistStore(
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero)),
            new JsonFileStore<SavedPlaylistsFile>(path));

        (await store.GetAllAsync(CancellationToken.None)).Should().BeEmpty();
    }

    // JSON corrupto: se aparta a .corrupt y no se sobrescribe en
    // silencio con el siguiente guardado.
    [Fact]
    public async Task Should_QuarantineCorruptJson_When_FileIsNotValidJson()
    {
        string path = PathFor("playlists.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(path, "{esto no es json", TestContext.Current.CancellationToken);
        var store = new JsonFileStore<SavedPlaylistsFile>(path);

        SavedPlaylistsFile? result = await store.ReadAsync(CancellationToken.None);

        result.Should().BeNull();
        File.Exists(path).Should().BeFalse();
        (await File.ReadAllTextAsync(path + ".corrupt", TestContext.Current.CancellationToken))
            .Should().Be("{esto no es json");
    }

    [Fact]
    public async Task Should_NotLeaveTemporaryFile_When_ValueIsWritten()
    {
        string path = PathFor("playlists.json");
        var store = new JsonFileStore<SavedPlaylistsFile>(path);

        await store.WriteAsync(new SavedPlaylistsFile([], null), CancellationToken.None);

        File.Exists(path).Should().BeTrue();
        File.Exists(path + ".tmp").Should().BeFalse();
    }

    // ToString redactado: ni la URL de la lista ni la EPG custom
    // (con credenciales) salen en un log.
    [Fact]
    public void Should_RedactUrls_When_SavedPlaylistIsPrinted()
    {
        var playlist = new SavedPlaylist(
            "id",
            "Test",
            new Uri("https://example.com/get.php?username=u&password=secret"),
            "Agent",
            30,
            null,
            EpgSourceMode.Custom,
            "https://epg.example.com/xmltv.php?username=u&password=secret2");

        string text = playlist.ToString();

        text.Should().Contain("example.com");
        text.Should().NotContain("secret");
        text.Should().NotContain("username");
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
