using AmiIptvPlayer.Application.Configuration;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using AwesomeAssertions;
using NSubstitute;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Configuration;

public sealed class ConfigurationTransferServiceTests
{
    private static readonly System.Text.Json.JsonSerializerOptions CamelCaseJson = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
    };

    private static readonly SavedPlaylist Playlist = new(
        "id-1",
        "Mi lista",
        new Uri("https://example.com/list.m3u?username=u&password=p"),
        "Agent/1.0",
        45,
        null,
        EpgSourceMode.Custom,
        "https://example.com/epg.xml");

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IThemeStore _themeStore = Substitute.For<IThemeStore>();
    private readonly IPlaylistCacheStore _playlistCacheStore =
        Substitute.For<IPlaylistCacheStore>();
    private readonly IEpgGuideStore _epgGuideStore = Substitute.For<IEpgGuideStore>();
    private readonly IEpgMatchStore _epgMatchStore = Substitute.For<IEpgMatchStore>();

    private ConfigurationTransferService CreateService() =>
        new(
            _playlistStore,
            _favouriteStore,
            _historyStore,
            _appSettingsStore,
            _themeStore,
            new FakeTimeProvider(DateTimeOffset.UnixEpoch),
            _playlistCacheStore,
            _epgGuideStore,
            _epgMatchStore);

    private void ArrangeCurrentConfiguration()
    {
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Playlist]);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Playlist);
        _themeStore.GetAsync(Arg.Any<CancellationToken>())
            .Returns(new ThemeChoice(ThemePreset.Custom, "#112233", true));
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>())
            .Returns([new Uri("https://example.test/fav.m3u8")]);
        _historyStore.GetRecentAsync(Arg.Any<CancellationToken>())
            .Returns([new Uri("https://example.test/recent.m3u8")]);
        _appSettingsStore.GetTmdbApiKeyAsync(Arg.Any<CancellationToken>())
            .Returns("tmdb-key");
        _appSettingsStore.GetHideAdultContentAsync(Arg.Any<CancellationToken>())
            .Returns(true);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>())
            .Returns(12);
        _appSettingsStore.GetPreferredAudioLanguageAsync(Arg.Any<CancellationToken>())
            .Returns("en");
        _appSettingsStore.GetPreferredSubtitleLanguageAsync(Arg.Any<CancellationToken>())
            .Returns("es");
        _appSettingsStore.GetAutoPlayOnReturnHomeAsync(Arg.Any<CancellationToken>())
            .Returns(true);
        _appSettingsStore.GetAutoPlayNextEpisodeAsync(Arg.Any<CancellationToken>())
            .Returns(false);
    }

    [Fact]
    public async Task Should_ExportEverythingConfigured_When_Exporting()
    {
        ArrangeCurrentConfiguration();

        string json = await CreateService().ExportJsonAsync(CancellationToken.None);

        Result<AppConfigurationExport> parsed = ConfigurationTransferService.Parse(json);
        parsed.IsSuccess.Should().BeTrue();
        AppConfigurationExport export = parsed.Value!;
        export.Version.Should().Be(AppConfigurationExport.CurrentVersion);
        export.ExportedAtUtc.Should().Be(DateTimeOffset.UnixEpoch);
        export.ActivePlaylistId.Should().Be("id-1");
        export.Playlists.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new ExportedPlaylist(
                "id-1",
                "Mi lista",
                Playlist.Url.AbsoluteUri,
                "Agent/1.0",
                45,
                "Custom",
                "https://example.com/epg.xml"));
        export.Settings.TmdbApiKey.Should().Be("tmdb-key");
        export.Settings.HideAdultContent.Should().BeTrue();
        export.Settings.EpgRefreshIntervalHours.Should().Be(12);
        export.Settings.PreferredAudioLanguage.Should().Be("en");
        export.Settings.PreferredSubtitleLanguage.Should().Be("es");
        export.Settings.AutoPlayOnReturnHome.Should().BeTrue();
        export.Settings.AutoPlayNextEpisode.Should().BeFalse();
        export.Theme.Should().Be(new ExportedTheme("Custom", "#112233", true));
        export.Favourites.Should().Equal("https://example.test/fav.m3u8");
        export.History.Should().Equal("https://example.test/recent.m3u8");
    }

    [Fact]
    public void Should_RejectFile_When_VersionIsNewerThanSupported()
    {
        string json = $$"""
            {
              "version": {{AppConfigurationExport.CurrentVersion + 1}},
              "exportedAtUtc": "2026-12-15T00:00:00+00:00",
              "playlists": [],
              "activePlaylistId": null,
              "settings": {
                "resetFiltersOnTabChange": true,
                "hideSeparators": true,
                "groupChannels": true,
                "hideAdultContent": false,
                "epgRefreshIntervalHours": 24,
                "playlistRefreshIntervalHours": 5,
                "refreshPlaylistOnStartup": false,
                "debugLoggingEnabled": false,
                "tmdbApiKey": null
              },
              "theme": null,
              "favourites": [],
              "history": []
            }
            """;

        Result<AppConfigurationExport> parsed = ConfigurationTransferService.Parse(json);

        parsed.IsFailure.Should().BeTrue();
        parsed.DomainError!.Code.Should().Be("configuration.unsupported_version");
    }

    [Fact]
    public void Should_RejectFile_When_JsonIsNotAConfiguration()
    {
        Result<AppConfigurationExport> parsed =
            ConfigurationTransferService.Parse("{ esto no es json");

        parsed.IsFailure.Should().BeTrue();
        parsed.DomainError!.Code.Should().Be("configuration.invalid_file");
    }

    [Fact]
    public void Should_RejectFile_When_PlaylistUrlIsNotHttp()
    {
        string json = """
            {
              "version": 1,
              "exportedAtUtc": "2026-12-15T00:00:00+00:00",
              "playlists": [
                {
                  "id": "id-1",
                  "name": "Rota",
                  "url": "file:///etc/passwd",
                  "userAgent": "",
                  "timeoutSeconds": 30,
                  "epgMode": "Default",
                  "epgCustomUrl": null
                }
              ],
              "activePlaylistId": "id-1",
              "settings": {
                "resetFiltersOnTabChange": true,
                "hideSeparators": true,
                "groupChannels": true,
                "hideAdultContent": false,
                "epgRefreshIntervalHours": 24,
                "playlistRefreshIntervalHours": 5,
                "refreshPlaylistOnStartup": false,
                "debugLoggingEnabled": false,
                "tmdbApiKey": null
              },
              "theme": null,
              "favourites": [],
              "history": []
            }
            """;

        Result<AppConfigurationExport> parsed = ConfigurationTransferService.Parse(json);

        parsed.IsFailure.Should().BeTrue();
        parsed.DomainError!.Code.Should().Be("configuration.invalid_file");
    }

    [Fact]
    public async Task Should_ReplaceConfigurationAndDeleteStaleCaches_When_Importing()
    {
        var removed = new SavedPlaylist(
            "old-id",
            "Vieja",
            new Uri("https://example.com/old.m3u"),
            "Agent",
            30,
            null);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>())
            .Returns([removed, Playlist]);
        var export = new AppConfigurationExport(
            AppConfigurationExport.CurrentVersion,
            DateTimeOffset.UnixEpoch,
            [
                new ExportedPlaylist(
                    "id-1",
                    "Mi lista",
                    Playlist.Url.AbsoluteUri,
                    "Agent/1.0",
                    45,
                    "Custom",
                    "https://example.com/epg.xml"),
            ],
            "id-1",
            new ExportedSettings(
                false,
                true,
                true,
                true,
                12,
                3,
                true,
                false,
                "tmdb-key"),
            new ExportedTheme("Blue", null, true),
            ["https://example.test/fav.m3u8", "no-es-una-url"],
            ["https://example.test/recent.m3u8"]);

        Result result = await CreateService().ImportAsync(export, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _playlistStore.Received(1).ReplaceAllAsync(
            Arg.Is<IReadOnlyList<SavedPlaylist>>(playlists =>
                playlists.Count == 1
                && playlists[0].Id == "id-1"
                && playlists[0].EpgMode == EpgSourceMode.Custom),
            "id-1",
            Arg.Any<CancellationToken>());
        await _appSettingsStore.Received(1)
            .SaveTmdbApiKeyAsync("tmdb-key", Arg.Any<CancellationToken>());
        await _appSettingsStore.Received(1)
            .SaveHideAdultContentAsync(true, Arg.Any<CancellationToken>());
        await _themeStore.Received(1).SaveAsync(
            new ThemeChoice(ThemePreset.Blue, null, true),
            Arg.Any<CancellationToken>());
        await _favouriteStore.Received(1).ReplaceAllAsync(
            Arg.Is<IReadOnlyList<Uri>>(urls => urls.Count == 1),
            Arg.Any<CancellationToken>());
        await _historyStore.Received(1).ReplaceAllAsync(
            Arg.Is<IReadOnlyList<Uri>>(urls => urls.Count == 1),
            Arg.Any<CancellationToken>());
        await _playlistCacheStore.Received(1)
            .DeleteAsync(removed.Url, Arg.Any<CancellationToken>());
        await _epgGuideStore.Received(1)
            .DeleteAsync("old-id", Arg.Any<CancellationToken>());
        await _epgMatchStore.Received(1)
            .DeleteAsync("old-id", Arg.Any<CancellationToken>());
        await _playlistCacheStore.DidNotReceive()
            .DeleteAsync(Playlist.Url, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ClearActivePlaylist_When_ImportedActiveDoesNotExist()
    {
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        var export = new AppConfigurationExport(
            AppConfigurationExport.CurrentVersion,
            DateTimeOffset.UnixEpoch,
            [],
            "no-existe",
            new ExportedSettings(true, true, true, false, 24, 5, false, false, null),
            null,
            [],
            []);

        Result result = await CreateService().ImportAsync(export, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _playlistStore.Received(1).ReplaceAllAsync(
            Arg.Any<IReadOnlyList<SavedPlaylist>>(),
            null,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Should_RejectFile_When_PlaylistIdsAreDuplicated()
    {
        var export = new AppConfigurationExport(
            AppConfigurationExport.CurrentVersion,
            DateTimeOffset.UnixEpoch,
            [
                new ExportedPlaylist(
                    "id-1", "Una", "https://example.com/a.m3u", "", 30, "Default", null),
                new ExportedPlaylist(
                    "id-1", "Otra", "https://example.com/b.m3u", "", 30, "Default", null),
            ],
            "id-1",
            new ExportedSettings(true, true, true, false, 24, 5, false, false, null),
            null,
            [],
            []);
        string json = System.Text.Json.JsonSerializer.Serialize(export, CamelCaseJson);

        Result<AppConfigurationExport> parsed = ConfigurationTransferService.Parse(json);

        parsed.IsFailure.Should().BeTrue();
        parsed.DomainError!.Code.Should().Be("configuration.invalid_file");
    }

    [Fact]
    public void Should_RejectFile_When_EpgCustomUrlIsNotHttp()
    {
        string json = """
            {
              "version": 1,
              "exportedAtUtc": "2026-12-15T00:00:00+00:00",
              "playlists": [
                {
                  "id": "id-1",
                  "name": "Rota",
                  "url": "https://example.com/list.m3u",
                  "userAgent": "",
                  "timeoutSeconds": 30,
                  "epgMode": "Custom",
                  "epgCustomUrl": "file:///etc/passwd"
                }
              ],
              "activePlaylistId": "id-1",
              "settings": {
                "resetFiltersOnTabChange": true,
                "hideSeparators": true,
                "groupChannels": true,
                "hideAdultContent": false,
                "epgRefreshIntervalHours": 24,
                "playlistRefreshIntervalHours": 5,
                "refreshPlaylistOnStartup": false,
                "debugLoggingEnabled": false,
                "tmdbApiKey": null
              },
              "theme": null,
              "favourites": [],
              "history": []
            }
            """;

        Result<AppConfigurationExport> parsed = ConfigurationTransferService.Parse(json);

        parsed.IsFailure.Should().BeTrue();
        parsed.DomainError!.Code.Should().Be("configuration.invalid_file");
    }

    [Fact]
    public void Should_RejectFile_When_JsonExceedsSizeLimit()
    {
        string json = new(' ', ConfigurationTransferService.MaxImportJsonLength + 1);

        Result<AppConfigurationExport> parsed = ConfigurationTransferService.Parse(json);

        parsed.IsFailure.Should().BeTrue();
        parsed.DomainError!.Code.Should().Be("configuration.invalid_file");
    }

    [Fact]
    public async Task Should_NotTouchStores_When_ImportedConfigurationIsInvalid()
    {
        var export = new AppConfigurationExport(
            AppConfigurationExport.CurrentVersion,
            DateTimeOffset.UnixEpoch,
            [
                new ExportedPlaylist(
                    "id-1", "Rota", "file:///etc/passwd", "", 30, "Default", null),
            ],
            "id-1",
            new ExportedSettings(true, true, true, false, 24, 5, false, false, null),
            null,
            [],
            []);

        Result result = await CreateService().ImportAsync(export, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        await _playlistStore.DidNotReceive().ReplaceAllAsync(
            Arg.Any<IReadOnlyList<SavedPlaylist>>(),
            Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
        await _favouriteStore.DidNotReceive().ReplaceAllAsync(
            Arg.Any<IReadOnlyList<Uri>>(),
            Arg.Any<CancellationToken>());
        await _historyStore.DidNotReceive().ReplaceAllAsync(
            Arg.Any<IReadOnlyList<Uri>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_NormalizePlaylistAndTheme_When_ImportedValuesAreOutOfRange()
    {
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        var export = new AppConfigurationExport(
            AppConfigurationExport.CurrentVersion,
            DateTimeOffset.UnixEpoch,
            [
                new ExportedPlaylist(
                    "id-1",
                    "Mi lista",
                    "https://example.com/list.m3u",
                    "",
                    999_999,
                    "5",
                    null),
            ],
            "id-1",
            new ExportedSettings(true, true, true, false, 24, 5, false, false, null),
            new ExportedTheme("Custom", "no-es-un-hex", true),
            [],
            []);

        Result result = await CreateService().ImportAsync(export, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _playlistStore.Received(1).ReplaceAllAsync(
            Arg.Is<IReadOnlyList<SavedPlaylist>>(playlists =>
                playlists.Count == 1
                && playlists[0].TimeoutSeconds == 30
                && playlists[0].EpgMode == EpgSourceMode.Default),
            "id-1",
            Arg.Any<CancellationToken>());
        await _themeStore.DidNotReceive()
            .SaveAsync(Arg.Any<ThemeChoice>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ApplyPlayerDefaults_When_ImportedJsonPredatesPlayerSettings()
    {
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        // Fichero de una versión anterior: sin los cuatro ajustes
        // del reproductor en settings.
        string json = """
            {
              "version": 1,
              "exportedAtUtc": "2026-12-15T00:00:00+00:00",
              "playlists": [],
              "activePlaylistId": null,
              "settings": {
                "resetFiltersOnTabChange": true,
                "hideSeparators": true,
                "groupChannels": true,
                "hideAdultContent": false,
                "epgRefreshIntervalHours": 24,
                "playlistRefreshIntervalHours": 5,
                "refreshPlaylistOnStartup": false,
                "debugLoggingEnabled": false,
                "tmdbApiKey": null
              },
              "theme": null,
              "favourites": [],
              "history": []
            }
            """;
        Result<AppConfigurationExport> parsed = ConfigurationTransferService.Parse(json);
        parsed.IsSuccess.Should().BeTrue();

        Result result = await CreateService().ImportAsync(
            parsed.Value!,
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _appSettingsStore.Received(1)
            .SavePreferredAudioLanguageAsync("es", Arg.Any<CancellationToken>());
        await _appSettingsStore.Received(1)
            .SavePreferredSubtitleLanguageAsync("off", Arg.Any<CancellationToken>());
        await _appSettingsStore.Received(1)
            .SaveAutoPlayOnReturnHomeAsync(false, Arg.Any<CancellationToken>());
        await _appSettingsStore.Received(1)
            .SaveAutoPlayNextEpisodeAsync(true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_NormalizeAudioLanguageToSpanish_When_ImportedValueIsInvalid()
    {
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        var export = new AppConfigurationExport(
            AppConfigurationExport.CurrentVersion,
            DateTimeOffset.UnixEpoch,
            [],
            null,
            new ExportedSettings(
                true,
                true,
                true,
                false,
                24,
                5,
                false,
                false,
                null,
                PreferredAudioLanguage: "xx-inventado",
                PreferredSubtitleLanguage: "eng",
                AutoPlayOnReturnHome: true,
                AutoPlayNextEpisode: false),
            null,
            [],
            []);

        Result result = await CreateService().ImportAsync(export, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _appSettingsStore.Received(1)
            .SavePreferredAudioLanguageAsync("es", Arg.Any<CancellationToken>());
        await _appSettingsStore.Received(1)
            .SavePreferredSubtitleLanguageAsync("en", Arg.Any<CancellationToken>());
        await _appSettingsStore.Received(1)
            .SaveAutoPlayOnReturnHomeAsync(true, Arg.Any<CancellationToken>());
        await _appSettingsStore.Received(1)
            .SaveAutoPlayNextEpisodeAsync(false, Arg.Any<CancellationToken>());
    }
}
