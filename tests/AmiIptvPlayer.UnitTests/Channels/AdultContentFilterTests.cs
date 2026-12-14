using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.Channels;

// Pauta 40: filtro de contenido para adultos. El detector es el de
// AmiIptvParser (AdultContentFilter, con sus tests en la librería) y
// el ajuste vive en IAppSettingsStore (por defecto false); aquí se
// prueba que la app lo aplica en todas las secciones.
public sealed class AdultContentFilterTests
{
    private static readonly Uri NewsUri = new("https://example.test/news-one.m3u8");
    private static readonly Uri AdultMovieUri = new("https://example.test/adult-movie.mp4");
    private static readonly Uri MovieUri = new("https://example.test/movie-one.mp4");
    private static readonly Uri AdultEpisodeUri = new("https://example.test/adult-show-s1e1.m3u8");
    private static readonly Uri EpisodeUri = new("https://example.test/show-s1e1.m3u8");
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    private static PlaylistCatalog SampleParsed() => TestCatalog.Catalog(TestCatalog.Entry(1, "News One", NewsUri, null, "News", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "Peli Adulta", AdultMovieUri, null, "CINE PELÍCULAS XXX", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(3, "Zorro", MovieUri, null, "Cine", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(4, "Show Adulto S01E01", AdultEpisodeUri, null, "SERIES XXX", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(5, "Show Normal S01E01", EpisodeUri, null, "Series", AmiIptvParser.ContentKind.Episode, null, null));

    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, null);

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IEpgService _epgService = Substitute.For<IEpgService>();
    private readonly IEpgMatchStore _epgMatchStore = Substitute.For<IEpgMatchStore>();
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
    private readonly IChannelVariantPicker _variantPicker = Substitute.For<IChannelVariantPicker>();

    private ChannelsViewModel CreateChannelsViewModel(bool hideAdultContent)
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(SampleParsed());
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetHideAdultContentAsync(Arg.Any<CancellationToken>()).Returns(hideAdultContent);
        var playbackCoordinator = new PlaybackCoordinator();
        var player = new PlayerViewModel(playbackCoordinator, NullLogger<PlayerViewModel>.Instance);
        return new ChannelsViewModel(new ChannelsViewModelDependencies(
            service,
            _playlistStore,
            _favouriteStore,
            _historyStore,
            player,
            _appSettingsStore,
            NullLogger<ChannelsViewModel>.Instance,
            _epgService,
            _epgMatchStore,
            new FixedTimeProvider(),
            _epgDiagnosticsStore,
            _variantPicker,
            playbackCoordinator,
            NullLogService.Instance));
    }

    [Fact]
    public async Task Should_HideAdultGroups_When_HideAdultContentIsEnabled()
    {
        ChannelsViewModel viewModel = CreateChannelsViewModel(hideAdultContent: true);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Select(item => item.Title).Should().NotContain("Peli Adulta");
        viewModel.VisibleChannels.Select(item => item.Title).Should().Contain(["News One", "Zorro"]);
        viewModel.GroupNames.Should().NotContain("CINE PELÍCULAS XXX");
        viewModel.GroupNames.Should().NotContain("SERIES XXX");
        viewModel.GroupNames.Should().ContainInOrder("Todos", "News", "Cine", "Series");
    }

    [Fact]
    public async Task Should_ShowAdultGroups_When_HideAdultContentIsDisabled()
    {
        ChannelsViewModel viewModel = CreateChannelsViewModel(hideAdultContent: false);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Select(item => item.Title).Should().Contain("Peli Adulta");
        viewModel.GroupNames.Should().Contain("CINE PELÍCULAS XXX");
        viewModel.GroupNames.Should().Contain("SERIES XXX");
    }

    [Fact]
    public async Task Should_HideAdultMoviesFromCarouselsAndSections_When_HideAdultContentIsEnabled()
    {
        ChannelsViewModel viewModel = CreateChannelsViewModel(hideAdultContent: true);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        // Pauta 71: los carruseles se construyen diferidos tras entrar.
        await viewModel.WhenCarouselsBuiltAsync();

        viewModel.TopMovies.Select(item => item.Title).Should().NotContain("Peli Adulta");
        viewModel.TopMovies.Select(item => item.Title).Should().Contain("Zorro");
        viewModel.MovieGroupNames().Should().NotContain("CINE PELÍCULAS XXX");
        viewModel.QueryMoviesWindow(null, null, 0, 40).Items.Select(item => item.Title).Should().NotContain("Peli Adulta");
        viewModel.MovieSections.Select(section => section.Title).Should().NotContain("CINE PELÍCULAS XXX");
        viewModel.QuerySeriesWindow(null, null, 0, 40).Items.Select(series => series.Title).Should().NotContain("Show Adulto");
        viewModel.QuerySeriesWindow(null, null, 0, 40).Items.Select(series => series.Title).Should().Contain("Show Normal");
    }

    [Fact]
    public async Task Should_HideAdultGroups_When_SettingChangesAfterLoad()
    {
        ChannelsViewModel viewModel = CreateChannelsViewModel(hideAdultContent: false);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        viewModel.SelectedGroupName = "CINE PELÍCULAS XXX";

        _appSettingsStore.GetHideAdultContentAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(false);
        await viewModel.EnterMoviesTabAsync(TestContext.Current.CancellationToken);

        viewModel.GroupNames.Should().NotContain("CINE PELÍCULAS XXX");
        viewModel.SelectedGroupName.Should().Be(ChannelsViewModel.AllGroupsLabel);
        viewModel.VisibleChannels.Select(item => item.Title).Should().NotContain("Peli Adulta");
    }

    [Fact]
    public async Task Should_HideAdultMovies_When_HideAdultContentIsEnabledInMoviesAll()
    {
        ChannelsViewModel channels = CreateChannelsViewModel(hideAdultContent: true);
        var movies = new MoviesAllViewModel(channels, NullLogger<MoviesAllViewModel>.Instance);

        await movies.EnterAsync(TestContext.Current.CancellationToken);

        movies.VisibleMovies.Select(item => item.Title).Should().NotContain("Peli Adulta");
        movies.VisibleMovies.Select(item => item.Title).Should().Contain("Zorro");
        movies.MovieGroupNames.Should().NotContain("CINE PELÍCULAS XXX");
    }

    [Fact]
    public async Task Should_HideAdultSeries_When_HideAdultContentIsEnabledInSeriesList()
    {
        ChannelsViewModel channels = CreateChannelsViewModel(hideAdultContent: true);
        var series = new SeriesListViewModel(channels, NullLogger<SeriesListViewModel>.Instance);

        await series.EnterAsync(TestContext.Current.CancellationToken);

        series.FilteredSeriesGroups.Select(group => group.Title).Should().NotContain("Show Adulto");
        series.FilteredSeriesGroups.Select(group => group.Title).Should().Contain("Show Normal");
        series.SeriesGroupNames.Should().NotContain("SERIES XXX");
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
