using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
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
    private readonly IEpgMatchStore _epgMatchStore = Substitute.For<IEpgMatchStore>();
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
    private readonly PlayerViewModel _player = new(NullLogger<PlayerViewModel>.Instance);

    private static readonly DateTimeOffset FixedNow = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);
    private TimeProvider _timeProvider = TimeProvider.System;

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
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        return new ChannelsViewModel(new ChannelsViewModelDependencies(
            service,
            _playlistStore,
            _favouriteStore,
            _historyStore,
            _player,
            _appSettingsStore,
            NullLogger<ChannelsViewModel>.Instance,
            _epgService,
            _epgMatchStore,
            _timeProvider,
            _epgDiagnosticsStore));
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
    public void Should_MatchProgramme_When_TitleHasQualitySuffixAndEpgIdIsSlug()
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

        ChannelsViewModel.FindProgrammes(guide, new Channel(1, "ES - Antena 3 HD", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "La Mesa");
        ChannelsViewModel.FindProgrammes(guide, new Channel(2, "ES - AMC Living FHD", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "Minicasas sorprendentes");
    }

    [Fact]
    public void Should_MatchProgramme_When_EpgIdHasQualitySuffixAndTitleHasNot()
    {
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["antena3hd.es"] =
                [
                    new EpgProgramme(
                        "antena3hd.es",
                        "La Mesa",
                        new DateTimeOffset(2026, 12, 9, 22, 0, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 12, 10, 0, 40, 0, TimeSpan.Zero),
                        null,
                        null,
                        null),
                ],
            },
            new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero));

        ChannelsViewModel.FindProgrammes(guide, new Channel(1, "ES - Antena 3", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "La Mesa");
    }

    [Fact]
    public void Should_MatchProgramme_When_TvgIdIsPresent()
    {
        static EpgProgramme Programme(string channelId, string title) => new(
            channelId,
            title,
            new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 9, 21, 0, 0, TimeSpan.Zero),
            null,
            null,
            null);
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["la1.es"] = [Programme("la1.es", "Telediario")],
                ["antena3.es"] = [Programme("antena3.es", "La Mesa")],
            },
            new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero));

        // El título no casa con nada; manda el tvg-id.
        ChannelsViewModel.FindProgrammes(guide, new Channel(1, "Canal Sin Nombre", NewsUri, null, "Spain", DomainContentKind.Live, "LA 1 ES", null))
            .Should().ContainSingle(programme => programme.Title == "Telediario");
        ChannelsViewModel.FindProgrammes(guide, new Channel(2, "Otra Cosa", NewsUri, null, "Spain", DomainContentKind.Live, "Antena 3 ES", null))
            .Should().ContainSingle(programme => programme.Title == "La Mesa");
    }

    [Fact]
    public void Should_MatchProgramme_When_LogoHasEpgId()
    {
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["la1.es"] =
                [
                    new EpgProgramme(
                        "la1.es",
                        "Telediario",
                        new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 12, 9, 21, 0, 0, TimeSpan.Zero),
                        null,
                        null,
                        null),
                ],
            },
            new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero));

        ChannelsViewModel.FindProgrammes(guide, new Channel(1, "Canal Desconocido", NewsUri, "https://static.epg.best/es/LA1.es.png", "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "Telediario");
        ChannelsViewModel.FindProgrammes(guide, new Channel(2, "Canal Desconocido", NewsUri, "https://example.test/picons/la1.png", "Spain", DomainContentKind.Live, null, null))
            .Should().BeEmpty();
    }

    [Fact]
    public void Should_PreferTitle_When_TvgIdConflictsWithTitle()
    {
        static EpgProgramme Programme(string channelId, string title) => new(
            channelId,
            title,
            new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 9, 21, 0, 0, TimeSpan.Zero),
            null,
            null,
            null);
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["movistardeportes1.es"] = [Programme("movistardeportes1.es", "Deportes")],
                ["movistarestrenos.es"] = [Programme("movistarestrenos.es", "Estrenos")],
            },
            new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero));
        var channel = new Channel(1, "Movistar Estrenos FHD ES", NewsUri, null, "Spain", DomainContentKind.Live, "Movistar Deportes 1 ES", null);

        ChannelsViewModel.FindProgrammes(guide, channel)
            .Should().ContainSingle(programme => programme.Title == "Estrenos");
        ChannelsViewModel.FindTvgIdConflict(guide, channel)
            .Should().Be(("movistardeportes1.es", "movistarestrenos.es"));
    }

    [Fact]
    public async Task Should_IncludeConflict_When_TvgIdConflictsWithTitle()
    {
        _timeProvider = new FixedTimeProvider(FixedNow);
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["movistardeportes1.es"] =
                [
                    new EpgProgramme(
                        "movistardeportes1.es",
                        "Deportes",
                        new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 12, 9, 21, 0, 0, TimeSpan.Zero),
                        null,
                        null,
                        null),
                ],
                ["movistarestrenos.es"] =
                [
                    new EpgProgramme(
                        "movistarestrenos.es",
                        "Estrenos",
                        new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 12, 9, 21, 0, 0, TimeSpan.Zero),
                        null,
                        null,
                        null),
                ],
            },
            FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<CancellationToken>()).Returns(guide);
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ParsedPlaylist(
            [
                new ParsedPlaylistEntry(1, "Movistar Estrenos FHD ES", NewsUri, null, "Spain", DomainContentKind.Live, "Movistar Deportes 1 ES", null),
            ],
            ["Spain"],
            null));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        await _epgDiagnosticsStore.Received(1).SaveAsync(
            Arg.Is<string>(report => report.Contains("Conflictos tvg-id vs título: 1")
                && report.Contains("Movistar Estrenos FHD ES | Movistar Deportes 1 ES | movistardeportes1.es | movistarestrenos.es")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Should_MatchProgramme_When_TitleUsesRealPlaylistNames()
    {
        static EpgProgramme Programme(string channelId, string title) => new(
            channelId,
            title,
            new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 9, 21, 0, 0, TimeSpan.Zero),
            null,
            null,
            null);
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["la1.es"] = [Programme("la1.es", "Telediario")],
                ["la2.es"] = [Programme("la2.es", "Documental")],
                ["antena3.es"] = [Programme("antena3.es", "La Mesa")],
                ["aragontv.es"] = [Programme("aragontv.es", "Aragón Noticias")],
                ["aragontvint.es"] = [Programme("aragontvint.es", "Lo mejor de Aragón")],
                ["amcliving.es"] = [Programme("amcliving.es", "Minicasas sorprendentes")],
            },
            new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero));

        ChannelsViewModel.FindProgrammes(guide, new Channel(1, "La 1 ES", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "Telediario");
        ChannelsViewModel.FindProgrammes(guide, new Channel(2, "LA 1 FHD ES", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "Telediario");
        ChannelsViewModel.FindProgrammes(guide, new Channel(3, "TVE LA 1 ES", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "Telediario");
        ChannelsViewModel.FindProgrammes(guide, new Channel(4, "TVE LA 2 ES", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "Documental");
        ChannelsViewModel.FindProgrammes(guide, new Channel(5, "Antena 3 HD ES", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "La Mesa");
        ChannelsViewModel.FindProgrammes(guide, new Channel(6, "Antena 3 FHD ES", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "La Mesa");
        ChannelsViewModel.FindProgrammes(guide, new Channel(7, "ES - Aragón TV", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "Aragón Noticias");
        ChannelsViewModel.FindProgrammes(guide, new Channel(8, "ES - Aragón TV Int", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "Lo mejor de Aragón");
        ChannelsViewModel.FindProgrammes(guide, new Channel(9, "ES - AMC Living", NewsUri, null, "Spain", DomainContentKind.Live, null, null))
            .Should().ContainSingle(programme => programme.Title == "Minicasas sorprendentes");
    }

    [Fact]
    public async Task Should_WriteEpgDiagnostics_When_ListIsEnriched()
    {
        _timeProvider = new FixedTimeProvider(FixedNow);
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["la1.es"] =
                [
                    new EpgProgramme(
                        "la1.es",
                        "Telediario",
                        new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 12, 9, 21, 0, 0, TimeSpan.Zero),
                        null,
                        null,
                        null),
                ],
            },
            FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<CancellationToken>()).Returns(guide);
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ParsedPlaylist(
            [
                new ParsedPlaylistEntry(1, "La 1 ES", NewsUri, null, "Spain", DomainContentKind.Live, null, null),
                new ParsedPlaylistEntry(2, "Canal Sin EPG", SportUri, null, "Spain", DomainContentKind.Live, null, null),
            ],
            ["Spain"],
            null));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        await _epgDiagnosticsStore.Received(1).SaveAsync(
            Arg.Is<string>(report => report.Contains("Canales de la lista: 2")
                && report.Contains("Canales con EPG: 1")
                && report.Contains("Con match: 1")
                && report.Contains("Sin match: 1")
                && report.Contains("La 1 ES | - | la1 | la1.es")
                && report.Contains("Canal Sin EPG | - | canalsinepg")),
            Arg.Any<CancellationToken>());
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

    [Fact]
    public async Task Should_UsePersistedMatches_When_SavedMatchesAreValid()
    {
        _timeProvider = new FixedTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<CancellationToken>()).Returns(guide);
        _epgMatchStore.GetAsync(Arg.Any<CancellationToken>()).Returns(
            new EpgMatchSet("id", FixedNow, [new EpgChannelMatch(NewsUri.AbsoluteUri, "news.one")]));
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        channel.Title.Should().Be("News One");
        channel.HasEpgProgramme.Should().BeTrue();
        channel.CurrentProgrammeTitle.Should().Be("Evening News");
        await _epgMatchStore.DidNotReceive().SaveAsync(Arg.Any<EpgMatchSet>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_RegenerateMatches_When_SavedMatchesAreStale()
    {
        _timeProvider = new FixedTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<CancellationToken>()).Returns(guide);
        _epgMatchStore.GetAsync(Arg.Any<CancellationToken>()).Returns(
            new EpgMatchSet("id", FixedNow.AddDays(-1), [new EpgChannelMatch(NewsUri.AbsoluteUri, "news.one")]));
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        channel.HasEpgProgramme.Should().BeTrue();
        channel.CurrentProgrammeTitle.Should().Be("Evening News");
        await _epgMatchStore.Received(1).SaveAsync(
            Arg.Is<EpgMatchSet>(set => set.PlaylistId == "id"
                && set.EpgLoadedAt == FixedNow
                && set.Matches.Any(match => match.StreamUrl == NewsUri.AbsoluteUri && match.EpgChannelId == "news.one")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_RefreshEpg_When_CachedGuideIsOlderThanRefreshInterval()
    {
        _timeProvider = new FixedTimeProvider(FixedNow);
        EpgGuide oldGuide = CreateLiveGuide(FixedNow.AddHours(-25));
        EpgGuide freshGuide = CreateLiveGuide(FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<CancellationToken>()).Returns(oldGuide);
        _epgService.RefreshAsync(Arg.Any<CancellationToken>()).Returns(Result.Success(freshGuide));
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        await _epgService.Received(1).RefreshAsync(Arg.Any<CancellationToken>());
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        channel.HasEpgProgramme.Should().BeTrue();
        channel.CurrentProgrammeTitle.Should().Be("Evening News");
    }

    [Fact]
    public async Task Should_NotRefreshEpg_When_CachedGuideIsWithinRefreshInterval()
    {
        _timeProvider = new FixedTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow.AddHours(-1));
        _epgService.GetCachedGuideAsync(Arg.Any<CancellationToken>()).Returns(guide);
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        await _epgService.DidNotReceive().RefreshAsync(Arg.Any<CancellationToken>());
        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeTrue();
    }

    private static EpgGuide CreateLiveGuide(DateTimeOffset loadedAt) =>
        new(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["news.one"] =
                [
                    new EpgProgramme(
                        "news.one",
                        "Evening News",
                        new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 12, 9, 21, 0, 0, TimeSpan.Zero),
                        null,
                        null,
                        null),
                ],
            },
            loadedAt);

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;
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
