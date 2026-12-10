using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Channels;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.Channels;

// Pauta 40: filtro de contenido para adultos. El detector vive en
// Domain (AdultContentFilter) y el ajuste en IAppSettingsStore
// (Get/SaveHideAdultContentAsync, por defecto false).
public sealed class AdultContentFilterTests
{
    [Fact]
    public void Should_ReturnTrue_When_GroupNameContainsXxx() =>
        AdultContentFilter.IsAdultGroup("CINE PELÍCULAS XXX").Should().BeTrue();

    [Fact]
    public void Should_ReturnTrue_When_GroupNameIsOnlyXxx() =>
        AdultContentFilter.IsAdultGroup("XXX").Should().BeTrue();

    [Fact]
    public void Should_ReturnTrue_When_GroupNameContainsAdultWord()
    {
        AdultContentFilter.IsAdultGroup("ADULTOS").Should().BeTrue();
        AdultContentFilter.IsAdultGroup("Cine para adultos").Should().BeTrue();
        AdultContentFilter.IsAdultGroup("Canal porno").Should().BeTrue();
    }

    [Fact]
    public void Should_ReturnTrue_When_GroupNameContainsAdultWordWithAccent() =>
        AdultContentFilter.IsAdultGroup("CINE ERÓTICO").Should().BeTrue();

    [Fact]
    public void Should_ReturnFalse_When_GroupNameIsNotAdult()
    {
        AdultContentFilter.IsAdultGroup("Cine").Should().BeFalse();
        AdultContentFilter.IsAdultGroup("Series").Should().BeFalse();
        AdultContentFilter.IsAdultGroup("News").Should().BeFalse();
    }

    [Fact]
    public void Should_ReturnFalse_When_GroupNameOnlyContainsAdultWordAsPartOfAnotherWord() =>
        AdultContentFilter.IsAdultGroup("SEXTO").Should().BeFalse();

    [Fact]
    public void Should_ReturnFalse_When_GroupNameIsNullOrEmpty()
    {
        AdultContentFilter.IsAdultGroup(null).Should().BeFalse();
        AdultContentFilter.IsAdultGroup(string.Empty).Should().BeFalse();
        AdultContentFilter.IsAdultGroup("   ").Should().BeFalse();
    }

    private static readonly Uri NewsUri = new("https://example.test/news-one.m3u8");
    private static readonly Uri AdultMovieUri = new("https://example.test/adult-movie.mp4");
    private static readonly Uri MovieUri = new("https://example.test/movie-one.mp4");
    private static readonly Uri AdultEpisodeUri = new("https://example.test/adult-show-s1e1.m3u8");
    private static readonly Uri EpisodeUri = new("https://example.test/show-s1e1.m3u8");
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    private static readonly ParsedPlaylist SampleParsed = new(
        [
            new ParsedPlaylistEntry(1, "News One", NewsUri, null, "News", DomainContentKind.Live, null, null),
            new ParsedPlaylistEntry(2, "Peli Adulta", AdultMovieUri, null, "CINE PELÍCULAS XXX", DomainContentKind.Movie, null, null),
            new ParsedPlaylistEntry(3, "Zorro", MovieUri, null, "Cine", DomainContentKind.Movie, null, null),
            new ParsedPlaylistEntry(4, "Show Adulto S01E01", AdultEpisodeUri, null, "SERIES XXX", DomainContentKind.Episode, null, null),
            new ParsedPlaylistEntry(5, "Show Normal S01E01", EpisodeUri, null, "Series", DomainContentKind.Episode, null, null),
        ],
        ["News", "CINE PELÍCULAS XXX", "Cine", "SERIES XXX", "Series"],
        null);

    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, true, null);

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
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(SampleParsed);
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
            TimeProvider.System,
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

        viewModel.TopMovies.Select(item => item.Title).Should().NotContain("Peli Adulta");
        viewModel.TopMovies.Select(item => item.Title).Should().Contain("Zorro");
        viewModel.MovieGroupNames().Should().NotContain("CINE PELÍCULAS XXX");
        viewModel.GetMoviesSorted(null).Select(item => item.Title).Should().NotContain("Peli Adulta");
        viewModel.MovieSections.Select(section => section.Title).Should().NotContain("CINE PELÍCULAS XXX");
        viewModel.SeriesGroups.Select(series => series.Title).Should().NotContain("Show Adulto");
        viewModel.SeriesGroups.Select(series => series.Title).Should().Contain("Show Normal");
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
}
