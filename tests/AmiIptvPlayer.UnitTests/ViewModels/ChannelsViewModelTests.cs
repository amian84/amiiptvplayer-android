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

namespace AmiIptvPlayer.UnitTests.ViewModels;

public sealed class ChannelsViewModelTests
{
    private static readonly Uri NewsUri = new("https://example.test/news-one.m3u8");
    private static readonly Uri MovieUri = new("https://example.test/movie-one.mp4");
    private static readonly Uri SportUri = new("https://example.test/sport-one.m3u8");
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    private static readonly ParsedPlaylist SampleParsed = new(
        [
            new ParsedPlaylistEntry(1, "News One", NewsUri, null, "News", DomainContentKind.Live, null, null),
            new ParsedPlaylistEntry(2, "Movie One", MovieUri, null, "Movies", DomainContentKind.Movie, null, null),
            new ParsedPlaylistEntry(3, "Sport One", SportUri, null, "Sports", DomainContentKind.Live, null, null),
        ],
        ["News", "Movies", "Sports"],
        null);

    private static readonly ParsedPlaylist ReloadedParsed = new(
        [
            new ParsedPlaylistEntry(1, "News One", NewsUri, null, "News", DomainContentKind.Live, null, null),
        ],
        ["News"],
        null);

    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, true, null);

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IEpgService _epgService = Substitute.For<IEpgService>();
    private readonly PlayerViewModel _player = new(NullLogger<PlayerViewModel>.Instance);

    private ChannelsViewModel CreateViewModel(IPlaylistLoader? loader = null)
    {
        IPlaylistLoader effectiveLoader = loader ?? Substitute.For<IPlaylistLoader>();
        if (loader is null)
        {
            effectiveLoader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(SampleParsed);
        }

        var service = new PlaylistService(effectiveLoader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([SportUri]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        _epgService.GetCachedGuideAsync(Arg.Any<CancellationToken>()).Returns((EpgGuide?)null);
        return new ChannelsViewModel(new ChannelsViewModelDependencies(
            service,
            _playlistStore,
            _favouriteStore,
            _historyStore,
            _player,
            _appSettingsStore,
            NullLogger<ChannelsViewModel>.Instance,
            _epgService,
            TimeProvider.System));
    }

    [Fact]
    public async Task Should_FilterBySearchText_When_SearchTextIsSet()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.SearchText = "news";

        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("News One");
    }

    [Fact]
    public async Task Should_FilterByGroup_When_GroupIsSelected()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.SelectedGroup = "Sports";

        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("Sport One");
        viewModel.SelectedGroupName.Should().Be("Sports");
    }

    [Fact]
    public async Task Should_ListTodosFirst_When_PlaylistIsLoaded()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.GroupNames.Should().ContainInOrder("Todos", "News", "Movies", "Sports");
        viewModel.SelectedGroupName.Should().Be("Todos");
        viewModel.SelectedGroup.Should().BeNull();
    }

    [Fact]
    public async Task Should_FilterByGroup_When_SelectedGroupNameIsSet()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.SelectedGroupName = "Sports";

        viewModel.SelectedGroup.Should().Be("Sports");
        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("Sport One");
    }

    [Fact]
    public async Task Should_ShowAllChannels_When_SelectedGroupNameIsTodos()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        viewModel.SelectedGroupName = "Sports";

        viewModel.SelectedGroupName = "Todos";

        viewModel.SelectedGroup.Should().BeNull();
        viewModel.VisibleChannels.Should().HaveCount(3);
    }

    [Fact]
    public async Task Should_ReturnToTodos_When_ResetFilterIsCalled()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        viewModel.SelectedGroupName = "Sports";

        viewModel.ResetFilter();

        viewModel.SelectedGroupName.Should().Be("Todos");
        viewModel.SelectedGroup.Should().BeNull();
        viewModel.VisibleChannels.Should().HaveCount(3);
    }

    [Fact]
    public async Task Should_ReturnToTodos_When_PlaylistIsReloaded()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(SampleParsed, ReloadedParsed);
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        viewModel.SelectedGroupName = "Sports";

        await viewModel.ReloadAsync(TestContext.Current.CancellationToken);

        viewModel.GroupNames.Should().ContainInOrder("Todos", "News");
        viewModel.SelectedGroupName.Should().Be("Todos");
        viewModel.SelectedGroup.Should().BeNull();
        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("News One");
    }

    [Fact]
    public async Task Should_ShowOnlyFavourites_When_ShowFavouritesOnlyIsTrue()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.ShowFavouritesOnly = true;

        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("Sport One");
    }

    [Fact]
    public async Task Should_FilterByMovieKind_When_FilterKindIsMovie()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.FilterKind = DomainContentKind.Movie;

        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("Movie One");
    }

    [Fact]
    public async Task Should_AddFavourite_When_ToggleFavouriteIsInvokedOnNonFavourite()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];

        await viewModel.ToggleFavouriteCommand.ExecuteAsync(channel);

        channel.IsFavourite.Should().BeTrue();
        await _favouriteStore.Received(1).AddAsync(NewsUri, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_RemoveFavourite_When_ToggleFavouriteIsInvokedOnFavourite()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels.First(item => item.Title == "Sport One");

        await viewModel.ToggleFavouriteCommand.ExecuteAsync(channel);

        channel.IsFavourite.Should().BeFalse();
        await _favouriteStore.Received(1).RemoveAsync(SportUri, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_PlayChannelAndRecordHistory_When_ChannelIsSelected()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];

        viewModel.SelectedChannel = channel;
        await WaitUntilAsync(() => _player.CurrentChannel is not null);

        _player.CurrentChannel.Should().Be(channel);
        await _historyStore.Received(1).AddAsync(NewsUri, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ResetFilters_When_EnteringFavouritesTabAndResetIsEnabled()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        viewModel.SearchText = "news";

        await viewModel.EnterFavouritesTabAsync(TestContext.Current.CancellationToken);

        viewModel.SearchText.Should().BeEmpty();
        viewModel.ShowFavouritesOnly.Should().BeTrue();
        viewModel.VisibleChannels.Should().HaveCount(1);
    }

    [Fact]
    public async Task Should_PreserveFilters_When_EnteringFavouritesTabAndResetIsDisabled()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(false);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        viewModel.SearchText = "sport";

        await viewModel.EnterFavouritesTabAsync(TestContext.Current.CancellationToken);

        viewModel.SearchText.Should().Be("sport");
        viewModel.ShowFavouritesOnly.Should().BeTrue();
        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("Sport One");
    }

    [Fact]
    public async Task Should_FilterFavouritesByKind_When_FavouriteKindIsMovie()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([SportUri, MovieUri]);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.EnterFavouritesTabAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("Sport One");

        viewModel.FavouriteKind = DomainContentKind.Movie;

        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("Movie One");
    }

    [Fact]
    public async Task Should_BuildMovieSections_When_PlaylistIsLoaded()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.MovieSections.Should().ContainSingle(section => section.Title == "Top 10");
        viewModel.MovieSections.First(section => section.Title == "Top 10").Items.Should().ContainSingle(item => item.Title == "Movie One");
        viewModel.HasNoSeriesSections.Should().BeTrue();
    }

    [Fact]
    public async Task Should_ReturnEpgUnavailable_When_BuildChannelInfoHasNoProgramme()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];

        (string title, string message) = ChannelsViewModel.BuildChannelInfo(channel);

        title.Should().Be("News One");
        message.Should().Be("EPG no disponible.");
        channel.EpgStatusText.Should().Be("Sin EPG — configúrala en Ajustes.");
    }

    [Fact]
    public async Task Should_SetInlineSource_When_PlayInlineIsInvoked()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];

        viewModel.PlayInlineCommand.Execute(channel);

        viewModel.InlineChannel.Should().Be(channel);
        viewModel.InlineSource.Should().NotBeNull();
        viewModel.InlineNowPlaying.Should().Be("News One");
        viewModel.HasInlineChannel.Should().BeTrue();
    }

    [Fact]
    public async Task Should_SetEpisodeKind_When_EnteringSeriesTab()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        await viewModel.EnterSeriesTabAsync(TestContext.Current.CancellationToken);

        viewModel.FilterKind.Should().Be(DomainContentKind.Episode);
        viewModel.VisibleChannels.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_SetErrorMessage_When_PlaylistLoadThrows()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ParsedPlaylist>(new InvalidOperationException("boom")));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.ErrorMessage.Should().NotBeNull();
    }

    [Fact]
    public void Should_MatchProgramme_When_TitleHasCountryPrefixAndEpgIdIsSlug()
    {
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["amcliving.es"] =
                [
                    new EpgProgramme(
                        "amcliving.es",
                        "Minicasas sorprendentes",
                        new DateTimeOffset(2026, 12, 9, 23, 25, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 12, 9, 23, 55, 0, TimeSpan.Zero),
                        null,
                        null,
                        null),
                ],
            },
            new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero));
        var channel = new Channel(1, "ES - AMC Living", NewsUri, null, "Spain", DomainContentKind.Live, null, null);

        IReadOnlyList<EpgProgramme> programmes = ChannelsViewModel.FindProgrammes(guide, channel);

        programmes.Should().HaveCount(1);
        programmes[0].Title.Should().Be("Minicasas sorprendentes");
    }

    [Fact]
    public void Should_MatchProgramme_When_TitleHasAccentsAndEpgIdIsSlug()
    {
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["antena3.es"] =
                [
                    new EpgProgramme(
                        "antena3.es",
                        "La Mesa",
                        new DateTimeOffset(2026, 12, 9, 22, 0, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 12, 10, 0, 40, 0, TimeSpan.Zero),
                        null,
                        null,
                        null),
                ],
                ["7regiondemurcia.es"] =
                [
                    new EpgProgramme(
                        "7regiondemurcia.es",
                        "Informativo",
                        new DateTimeOffset(2026, 12, 9, 22, 0, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero),
                        null,
                        null,
                        null),
                ],
            },
            new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero));

        ChannelsViewModel.FindProgrammes(guide, new Channel(1, "ES - Antena 3", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "La Mesa");
        ChannelsViewModel.FindProgrammes(guide, new Channel(2, "ES - 7 Región de Murcia", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "Informativo");
    }

    [Fact]
    public void Should_NotMatchProgramme_When_SlugDoesNotMatchAnyChannel()
    {
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["amcliving.es"] =
                [
                    new EpgProgramme(
                        "amcliving.es",
                        "Minicasas sorprendentes",
                        new DateTimeOffset(2026, 12, 9, 23, 25, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 12, 9, 23, 55, 0, TimeSpan.Zero),
                        null,
                        null,
                        null),
                ],
            },
            new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero));
        var channel = new Channel(1, "ES - Antena 3", NewsUri, null, "Spain", DomainContentKind.Live, null, null);

        ChannelsViewModel.FindProgrammes(guide, channel).Should().BeEmpty();
    }

    // Bounded condition polling for the fire-and-forget selection path:
    // no wall-clock waits, the loop only yields until the task completes.
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 100 && !condition(); i++)
        {
            await Task.Yield();
        }
    }
}
