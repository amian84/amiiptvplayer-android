using System.Collections.Specialized;
using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Errors;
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

    // Catálogo nuevo por test: el de la librería cachea claves de
    // agrupación, así que compartirlo entre tests en paralelo es
    // estado mutable compartido.
    private static PlaylistCatalog SampleCatalog() => TestCatalog.Catalog(TestCatalog.Entry(1, "News One", NewsUri, null, "News", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "Movie One", MovieUri, null, "Movies", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(3, "Sport One", SportUri, null, "Sports", AmiIptvParser.ContentKind.Live, null, null));

    private static PlaylistCatalog ReloadedCatalog() => TestCatalog.Catalog(TestCatalog.Entry(1, "News One", NewsUri, null, "News", AmiIptvParser.ContentKind.Live, null, null));

    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, null);

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IEpgService _epgService = Substitute.For<IEpgService>();
    private readonly IEpgMatchStore _epgMatchStore = Substitute.For<IEpgMatchStore>();
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
    private readonly IChannelVariantPicker _variantPicker = Substitute.For<IChannelVariantPicker>();
    private readonly PlaybackCoordinator _playbackCoordinator;
    private readonly PlayerViewModel _player;

    public ChannelsViewModelTests()
    {
        // El coordinador es el mismo para el reproductor en línea y el de
        // pantalla completa, como en la app (singleton).
        _playbackCoordinator = new PlaybackCoordinator();
        _player = new PlayerViewModel(_playbackCoordinator, NullLogger<PlayerViewModel>.Instance);
    }

    private static readonly DateTimeOffset FixedNow = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);
    private TimeProvider _timeProvider = TimeProvider.System;

    private ChannelsViewModel CreateViewModel(
        IPlaylistLoader? loader = null,
        IPlaylistCacheStore? cacheStore = null,
        int playlistRefreshIntervalHours = 5,
        bool refreshPlaylistOnStartup = false)
    {
        IPlaylistLoader effectiveLoader = loader ?? Substitute.For<IPlaylistLoader>();
        if (loader is null)
        {
            effectiveLoader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(SampleCatalog());
        }

        var service = new PlaylistService(effectiveLoader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([SportUri]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        _appSettingsStore.GetPlaylistRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(playlistRefreshIntervalHours);
        _appSettingsStore.GetRefreshPlaylistOnStartupAsync(Arg.Any<CancellationToken>()).Returns(refreshPlaylistOnStartup);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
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
            _epgDiagnosticsStore,
            _variantPicker,
            _playbackCoordinator,
            NullLogService.Instance,
            cacheStore ?? NullPlaylistCacheStore.Instance));
    }

    [Fact]
    public async Task Should_FilterBySearchText_When_SearchTextIsSet()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.SearchText = "news";
        await viewModel.WhenFilterAppliedAsync();

        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("News One");
    }

    [Fact]
    public async Task Should_FilterByGroup_When_GroupIsSelected()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.SelectedGroup = "Sports";
        await viewModel.WhenFilterAppliedAsync();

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
        await viewModel.WhenFilterAppliedAsync();

        viewModel.SelectedGroup.Should().Be("Sports");
        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("Sport One");
    }

    // Pauta 36: la búsqueda de arriba busca dentro del grupo
    // seleccionado, no en toda la lista: con el grupo "News", "sport"
    // no encuentra nada aunque "Sport One" exista en otro grupo.
    [Fact]
    public async Task Should_SearchWithinSelectedGroup_When_GroupAndSearchTextAreSet()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        viewModel.SelectedGroupName = "News";

        viewModel.SearchText = "sport";
        await viewModel.WhenFilterAppliedAsync();

        viewModel.VisibleChannels.Should().BeEmpty();

        viewModel.SearchText = "news";
        await viewModel.WhenFilterAppliedAsync();

        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("News One");
    }

    [Fact]
    public async Task Should_ShowAllChannels_When_SelectedGroupNameIsTodos()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        viewModel.SelectedGroupName = "Sports";

        viewModel.SelectedGroupName = "Todos";
        await viewModel.WhenFilterAppliedAsync();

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
        await viewModel.WhenFilterAppliedAsync();

        viewModel.SelectedGroupName.Should().Be("Todos");
        viewModel.SelectedGroup.Should().BeNull();
        viewModel.VisibleChannels.Should().HaveCount(3);
    }

    [Fact]
    public async Task Should_ReturnToTodos_When_PlaylistIsReloaded()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(SampleCatalog(), ReloadedCatalog());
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
        await viewModel.WhenFilterAppliedAsync();

        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("Sport One");
    }

    [Fact]
    public async Task Should_FilterByMovieKind_When_FilterKindIsMovie()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.FilterKind = DomainContentKind.Movie;
        await viewModel.WhenFilterAppliedAsync();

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
    public async Task Should_PlayOnlyFirstChannel_When_TwoChannelsAreSelectedInQuickSuccession()
    {
        // Sin guard, dos toques rápidos apilan dos PlayerPage y suenan dos
        // MediaElement a la vez. La primera selección se bloquea en el
        // picker de variantes; la segunda debe ignorarse.
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "News One HD", NewsUri, null, "News", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "News One HD 1080", new Uri("https://example.test/news-one-1080.m3u8"), null, "News", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(3, "Sport One", SportUri, null, "Sports", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        var picked = new TaskCompletionSource<int?>();
        var pickerCalled = new TaskCompletionSource();
        _variantPicker.PickVariantAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                pickerCalled.TrySetResult();
                return picked.Task;
            });

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        ChannelItemViewModel grouped = viewModel.VisibleChannels.First(channel => channel.Title == "News One HD");
        grouped.Variants.Should().HaveCount(2);
        ChannelItemViewModel sport = viewModel.VisibleChannels.First(channel => channel.Title == "Sport One");

        viewModel.SelectedChannel = grouped;
        await pickerCalled.Task;

        // Con el picker bloqueado, el guard está activo y la segunda
        // selección se ignora en el acto (sin esperas).
        viewModel.SelectedChannel = sport;

        picked.SetResult(0);
        await WaitUntilAsync(() => _player.CurrentChannel is not null);

        _player.CurrentChannel.Should().Be(grouped.Variants[0]);
        await _historyStore.Received(1).AddAsync(NewsUri, Arg.Any<CancellationToken>());
        await _historyStore.DidNotReceive().AddAsync(SportUri, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_PlaySecondChannel_When_FirstSelectionNavigationFails()
    {
        // El guard se libera en finally: si la navegación falla (en los
        // tests no hay Shell), el siguiente toque vuelve a reproducir.
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel news = viewModel.VisibleChannels.First(channel => channel.Title == "News One");
        ChannelItemViewModel sport = viewModel.VisibleChannels.First(channel => channel.Title == "Sport One");

        viewModel.SelectedChannel = news;
        await WaitUntilAsync(() => _player.CurrentChannel == news);

        viewModel.SelectedChannel = sport;
        await WaitUntilAsync(() => _player.CurrentChannel == sport);

        _player.CurrentChannel.Should().Be(sport);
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
        await viewModel.WhenFilterAppliedAsync();

        viewModel.VisibleChannels.Should().HaveCount(1);
        viewModel.VisibleChannels[0].Title.Should().Be("Movie One");
    }

    [Fact]
    public async Task Should_BuildMovieSections_When_PlaylistIsLoaded()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        // Pauta 71: los carruseles se construyen diferidos tras entrar.
        await viewModel.WhenCarouselsBuiltAsync();

        viewModel.MovieSections.Should().ContainSingle(section => section.Title == "Top 10");
        viewModel.MovieSections.First(section => section.Title == "Top 10").Items.Should().ContainSingle(item => item.Title == "Movie One");
        viewModel.QuerySeriesWindow(null, null, 0, 40).Total.Should().Be(0);
    }

    [Fact]
    public async Task Should_BuildSeriesGroups_When_PlaylistHasEpisodes()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "Sausage Party: Foodtopia (2024) S01E01", NewsUri, "https://example.test/sausage.png", "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(2, "Sausage Party: Foodtopia (2024) S01E02", MovieUri, "https://example.test/sausage.png", "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(3, "Sausage Party: Foodtopia (2024) S02E01", SportUri, "https://example.test/sausage.png", "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(4, "Queen of the South (2016) - English S04E02", PlaylistUri, null, "Series", AmiIptvParser.ContentKind.Episode, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        (IReadOnlyList<SeriesItem> items, int total) = viewModel.QuerySeriesWindow(null, null, 0, 40);
        total.Should().Be(2);
        // Las series salen ordenadas alfabéticamente por título.
        items[0].Title.Should().Be("Queen of the South");
        items[0].EpisodeCount.Should().Be(1);
        items[0].Seasons.Should().ContainSingle(season => season.Number == 4);
        items[1].Title.Should().Be("Sausage Party: Foodtopia");
        items[1].EpisodeCount.Should().Be(3);
        items[1].Seasons.Length.Should().Be(2);
        items[1].LogoUrl.Should().Be("https://example.test/sausage.png");
        items[1].Seasons.Select(season => season.Number).Should().ContainInOrder(1, 2);
    }

    [Fact]
    public async Task Should_PopulateHomeCarousels_When_PlaylistIsLoaded()
    {
        // Inicio sin la tira de solo logos: los carruseles Ahora TV /
        // Películas / Series se siguen construyendo al cargar la lista.
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        // Pauta 71: los carruseles se construyen diferidos tras entrar.
        await viewModel.WhenCarouselsBuiltAsync();

        viewModel.NowPlayingItems.Select(item => item.Title).Should().ContainInOrder("News One", "Sport One");
        viewModel.TopMovies.Should().ContainSingle(item => item.Title == "Movie One");
        viewModel.TopSeries.Should().BeEmpty();
    }

    [Fact]
    public void Should_BuildSeriesDetailRoute_When_SeriesKeyIsGiven() =>
        ChannelsViewModel.SeriesDetailRoute("sausagepartyfoodtopia")
            .Should().Be("SeriesDetailPage?series=sausagepartyfoodtopia");

    [Fact]
    public async Task Should_ReturnEpgUnavailable_When_BuildChannelInfoHasNoProgramme()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];

        (string title, string message) = ChannelsViewModel.BuildChannelInfo(channel);

        title.Should().Be("News One");
        message.Should().Be("EPG no disponible.");
        channel.EpgStatusText.Should().Be("Sin EPG — configúrala en «Mis listas».");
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
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PlaylistCatalog>(new InvalidOperationException("boom")));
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

        ChannelsViewModel.FindProgrammes(guide, new Channel(1, "Canal Desconocido", NewsUri, "https://example.test/es/LA1.es.png", "Spain", DomainContentKind.Live, null, null))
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
        _timeProvider = new FakeTimeProvider(FixedNow);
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
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guide);
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(TestCatalog.Catalog(TestCatalog.Entry(1, "Movistar Estrenos FHD ES", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, "Movistar Deportes 1 ES", null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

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
        _timeProvider = new FakeTimeProvider(FixedNow);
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
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guide);
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(TestCatalog.Catalog(TestCatalog.Entry(1, "La 1 ES", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
                TestCatalog.Entry(2, "Canal Sin EPG", SportUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        await _epgDiagnosticsStore.Received(1).SaveAsync(
            Arg.Is<string>(report => report.Contains("Canales en directo de la lista: 2")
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
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guide);
        _epgMatchStore.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(
            new EpgMatchSet("id", FixedNow, [new EpgChannelMatch(NewsUri.AbsoluteUri, "news.one")]));
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        channel.Title.Should().Be("News One");
        channel.HasEpgProgramme.Should().BeTrue();
        channel.CurrentProgrammeTitle.Should().Be("Evening News");
        await _epgMatchStore.DidNotReceive().SaveAsync(Arg.Any<EpgMatchSet>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_RegenerateMatches_When_SavedMatchesAreStale()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guide);
        _epgMatchStore.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(
            new EpgMatchSet("id", FixedNow.AddDays(-1), [new EpgChannelMatch(NewsUri.AbsoluteUri, "news.one")]));
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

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
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide oldGuide = CreateLiveGuide(FixedNow.AddHours(-25));
        EpgGuide freshGuide = CreateLiveGuide(FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(oldGuide);
        _epgService.RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(Result.Success(freshGuide));
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        await _epgService.Received(1).RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        channel.HasEpgProgramme.Should().BeTrue();
        channel.CurrentProgrammeTitle.Should().Be("Evening News");
    }

    [Fact]
    public async Task Should_NotRefreshEpg_When_CachedGuideIsWithinRefreshInterval()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow.AddHours(-1));
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guide);
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        await _epgService.DidNotReceive().RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeTrue();
    }

    // Pauta 60: sin guía de la fuente actual en caché, el
    // enriquecimiento la descarga de la fuente efectiva (por defecto
    // o custom, la resuelve EpgService).
    [Fact]
    public async Task Should_DownloadGuide_When_NoCachedGuideForCurrentSource()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns((EpgGuide?)null);
        _epgService.RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(Result.Success(guide));
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        await _epgService.Received(1).RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeTrue();
        viewModel.VisibleChannels[0].CurrentProgrammeTitle.Should().Be("Evening News");
    }

    // Pauta 60: al cambiar de modo o de lista, el matching guardado de
    // la fuente anterior no vale aunque la guía tenga la misma fecha.
    [Fact]
    public async Task Should_RegenerateMatches_When_EpgSourceChanges()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow) with { SourceHash = "fuente-nueva" };
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guide);
        _epgMatchStore.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(
            new EpgMatchSet(
                "id",
                FixedNow,
                [new EpgChannelMatch(NewsUri.AbsoluteUri, "news.one")],
                "fuente-vieja"));
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        await _epgMatchStore.Received(1).SaveAsync(
            Arg.Is<EpgMatchSet>(set => set.SourceHash == "fuente-nueva"),
            Arg.Any<CancellationToken>());
        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeTrue();
    }

    // Pauta 60: cambiar de modo reaplica la EPG sin recargar
    // la lista; si la fuente nueva no está disponible, los programas
    // antiguos desaparecen de los canales.
    [Fact]
    public async Task Should_ClearProgrammes_When_EpgSourceBecomesUnavailable()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>())
            .Returns(guide, (EpgGuide?)null);
        _epgService.RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure<EpgGuide>(EpgErrors.DefaultNotAvailable));
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();
        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeTrue();

        viewModel.ScheduleEpgRefresh();
        await viewModel.WhenEpgEnrichedAsync();

        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeFalse();
        viewModel.VisibleChannels[0].EpgStatusText.Should().Be("Sin EPG — configúrala en «Mis listas».");
    }

    // Pauta 71: aplicar la misma lista otra vez mientras el
    // enriquecimiento está en vuelo no lanza otro ni redescarga: se
    // coalesce en la tarea existente.
    [Fact]
    public async Task Should_CoalesceEnrichment_When_PlaylistIsReappliedWhileEpgIsInFlight()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow);
        var guideGate = new TaskCompletionSource<EpgGuide?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guideGate.Task);
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        await viewModel.ReloadAsync(TestContext.Current.CancellationToken);
        guideGate.SetResult(guide);
        await viewModel.WhenEpgEnrichedAsync();

        await _epgService.Received(1).GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
        await _epgService.DidNotReceive().RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeTrue();
        viewModel.VisibleChannels[0].CurrentProgrammeTitle.Should().Be("Evening News");
    }

    // Pauta 71: si el refresco en segundo plano de la guía caducada
    // falla (p. ej. timeout de Polly), la guía ya aplicada se
    // conserva; no desaparecen los programas.
    [Fact]
    public async Task Should_KeepAppliedGuide_When_BackgroundRefreshOfExpiredGuideFails()
    {
        var timeProvider = new FakeTimeProvider(FixedNow);
        _timeProvider = timeProvider;
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["news.one"] =
                [
                    new EpgProgramme(
                        "news.one",
                        "Evening News",
                        FixedNow.AddHours(-1),
                        FixedNow.AddHours(48),
                        null,
                        null,
                        null),
                ],
            },
            FixedNow.AddHours(-1));
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guide);
        _epgService.RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure<EpgGuide>(EpgErrors.DownloadFailed("La descarga agotó el tiempo de espera (example.test).")));
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();
        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeTrue();

        timeProvider.Advance(TimeSpan.FromHours(25));
        await viewModel.ReloadAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        await _epgService.Received(1).RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeTrue();
        viewModel.VisibleChannels[0].CurrentProgrammeTitle.Should().Be("Evening News");
    }

    // Pauta 71: tras un fallo en segundo plano no se reintenta en
    // bucle al reaplicar la lista; el refresco explícito sí salta la
    // espera.
    [Fact]
    public async Task Should_NotRetryEpgImmediately_When_BackgroundEnrichmentFailed()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns((EpgGuide?)null);
        _epgService.RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure<EpgGuide>(EpgErrors.DownloadFailed("La descarga agotó el tiempo de espera (example.test).")));
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();
        await _epgService.Received(1).RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());

        await viewModel.ReloadAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        await _epgService.Received(1).RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());

        viewModel.ScheduleEpgRefresh();
        await viewModel.WhenEpgEnrichedAsync();

        await _epgService.Received(2).RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
    }

    // Pauta 71: redescargar la misma guía (fecha nueva, mismos ids de
    // canal y misma fuente) reutiliza el matching persistido.
    [Fact]
    public async Task Should_ReusePersistedMatches_When_GuideWasRedownloadedWithSameChannelIds()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow) with { SourceHash = "fuente" };
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guide);
        _epgMatchStore.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(
            new EpgMatchSet(
                "id",
                FixedNow.AddDays(-2),
                [new EpgChannelMatch(NewsUri.AbsoluteUri, "news.one")],
                "fuente",
                guide.ComputeChannelIdsHash()));
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeTrue();
        await _epgMatchStore.DidNotReceive().SaveAsync(Arg.Any<EpgMatchSet>(), Arg.Any<CancellationToken>());
    }

    // Pauta 71: si ningún canal casa, el matching vacío se persiste
    // (con hash de ids) para no recalcularlo en cada arranque.
    [Fact]
    public async Task Should_PersistEmptyMatches_When_NoChannelMatchesTheGuide()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["otra.cosa"] =
                [
                    new EpgProgramme(
                        "otra.cosa",
                        "Otro programa",
                        FixedNow.AddHours(-1),
                        FixedNow.AddHours(1),
                        null,
                        null,
                        null),
                ],
            },
            FixedNow,
            "fuente",
            "example.test");
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guide);
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeFalse();
        await _epgMatchStore.Received(1).SaveAsync(
            Arg.Is<EpgMatchSet>(set => set.Matches.Count == 0
                && set.ChannelIdsHash == guide.ComputeChannelIdsHash()),
            Arg.Any<CancellationToken>());
    }

    // Y ese matching vacío guardado se reutiliza sin regenerar.
    [Fact]
    public async Task Should_ReuseEmptyPersistedMatches_When_SavedSetIsEmpty()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow) with { SourceHash = "fuente" };
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guide);
        _epgMatchStore.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(
            new EpgMatchSet("id", FixedNow.AddDays(-1), [], "fuente", guide.ComputeChannelIdsHash()));
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        await _epgMatchStore.DidNotReceive().SaveAsync(Arg.Any<EpgMatchSet>(), Arg.Any<CancellationToken>());
    }

    // Pauta 71: el matching por título prueba exacto y slug (O(1))
    // antes que el prefijo; el prefijo sigue casando cuando no hay
    // slug, en las dos direcciones.
    [Fact]
    public void Should_MatchBySlugBeforePrefix_When_TitleMatchesBothWays()
    {
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["news"] = [],
                ["news.one"] = [],
            },
            FixedNow);
        var channel = new Channel(1, "News One", NewsUri, null, "News", DomainContentKind.Live, null, null);

        ChannelsViewModel.FindTitleChannelId(guide, channel).Should().Be("news.one");
    }

    [Fact]
    public void Should_MatchByPrefix_When_NoExactOrSlugMatchExists()
    {
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["news.one"] = [],
            },
            FixedNow);
        var keyIsPrefix = new Channel(1, "news.one extra", NewsUri, null, "News", DomainContentKind.Live, null, null);
        var titleIsPrefix = new Channel(2, "News", SportUri, null, "News", DomainContentKind.Live, null, null);

        ChannelsViewModel.FindTitleChannelId(guide, keyIsPrefix).Should().Be("news.one");
        ChannelsViewModel.FindTitleChannelId(guide, titleIsPrefix).Should().Be("news.one");
    }

    // Pauta 71: entrar muestra la primera ventana sin esperar a los
    // carruseles, que llegan diferidos en segundo plano.
    [Fact]
    public async Task Should_ShowFirstWindowBeforeCarousels_When_PlaylistLoads()
    {
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().NotBeEmpty();
        await viewModel.WhenCarouselsBuiltAsync();
        viewModel.NowPlayingItems.Should().NotBeEmpty();
        viewModel.TopMovies.Should().NotBeEmpty();
    }

    // Pauta 58: la carga de la lista no espera a la EPG. Con la guía
    // bloqueada (descarga/deserialización lenta), InitializeAsync
    // termina y los canales ya se ven; el programa se aplica después,
    // en segundo plano.
    [Fact]
    public async Task Should_LoadPlaylistWithoutWaitingForEpg_When_EpgIsSlow()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        EpgGuide guide = CreateLiveGuide(FixedNow);
        var guideGate = new TaskCompletionSource<EpgGuide?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guideGate.Task);
        ChannelsViewModel viewModel = CreateViewModel();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().NotBeEmpty();
        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeFalse();

        guideGate.SetResult(guide);
        await viewModel.WhenEpgEnrichedAsync();

        viewModel.VisibleChannels[0].HasEpgProgramme.Should().BeTrue();
        viewModel.VisibleChannels[0].CurrentProgrammeTitle.Should().Be("Evening News");
    }

    // Pauta 25: "M+ HD 1080", "M+ HD" y "M+ SD" (con tvg-id distinto por
    // variante) son un solo elemento con popup de variantes; "M.
    // Originales" es otro canal distinto y no se agrupa con M+.
    [Fact]
    public async Task Should_GroupMovistarPlusVariants_When_TvgIdsDifferByVariant()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "M+ HD 1080", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, "M+ HD 1080", null),
            TestCatalog.Entry(2, "M+ HD", MovieUri, null, "Spain", AmiIptvParser.ContentKind.Live, "M+ HD", null),
            TestCatalog.Entry(3, "M+ SD", SportUri, null, "Spain", AmiIptvParser.ContentKind.Live, "M+ SD", null),
            TestCatalog.Entry(4, "M. Originales", new Uri("https://example.test/m-originales.m3u8"), null, "Spain", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().HaveCount(2);
        ChannelItemViewModel grouped = viewModel.VisibleChannels.First(channel => channel.Title == "M+ HD 1080");
        grouped.Variants.Should().HaveCount(3);
        viewModel.VisibleChannels.First(channel => channel.Title == "M. Originales").Variants.Should().BeNull();
    }

    [Fact]
    public async Task Should_HideSeparators_When_HideSeparatorsIsEnabled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "#1 ########## Spain", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "News One", MovieUri, null, "News", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(3, "#0 ES", SportUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().HaveCount(2);
        viewModel.VisibleChannels.Select(item => item.Title).Should().ContainInOrder("News One", "#0 ES");
    }

    [Fact]
    public async Task Should_ShowSeparators_When_HideSeparatorsIsDisabled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "#1 ########## Spain", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "News One", MovieUri, null, "News", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(false);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().HaveCount(2);
        viewModel.VisibleChannels[0].Title.Should().Be("#1 ########## Spain");
    }

    [Fact]
    public async Task Should_HideSeparatorsFromMovieSections_When_HideSeparatorsIsEnabled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "=========== MOVIES", NewsUri, null, "Movies", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(2, "Movie One", MovieUri, null, "Movies", AmiIptvParser.ContentKind.Movie, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        // Pauta 71: los carruseles se construyen diferidos tras entrar.
        await viewModel.WhenCarouselsBuiltAsync();

        viewModel.MovieSections.First(section => section.Title == "Top 10").Items
            .Should().ContainSingle(item => item.Title == "Movie One");
    }

    [Fact]
    public async Task Should_HideSeparatorsFromHomeCarousels_When_HideSeparatorsIsEnabled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "#1 ########## Spain", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "News One", MovieUri, null, "News", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        // Pauta 71: los carruseles se construyen diferidos tras entrar.
        await viewModel.WhenCarouselsBuiltAsync();

        viewModel.NowPlayingItems.Should().ContainSingle(item => item.Title == "News One");
    }

    [Fact]
    public async Task Should_GroupDuplicateChannels_When_GroupChannelsIsEnabled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "La 1 HD 1080", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "La 1 HD", MovieUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(3, "Antena 3 HD", SportUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(4, "Antena 3 FHD", PlaylistUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().HaveCount(2);
        viewModel.VisibleChannels[0].Title.Should().Be("La 1 HD 1080");
        viewModel.VisibleChannels[0].Variants.Should().HaveCount(2);
        viewModel.VisibleChannels[1].Title.Should().Be("Antena 3 HD");
        viewModel.VisibleChannels[1].Variants.Should().HaveCount(2);
    }

    // Pauta 56: el mismo canal en grupos distintos no se funde en un
    // solo elemento; cada grupo tiene el suyo y el selector de
    // variantes solo ofrece las de su grupo. Antes AXN salía con once
    // variantes mezcladas de varios grupos/regiones.
    [Fact]
    public async Task Should_NotGroupSameChannelAcrossGroups_When_GroupChannelsIsEnabled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "AXN HD 1080", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "AXN HD", MovieUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(3, "AXN HD", SportUri, null, "Regionales", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(4, "AXN", PlaylistUri, null, "Regionales", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().HaveCount(2);
        viewModel.VisibleChannels[0].Group.Should().Be("Spain");
        viewModel.VisibleChannels[0].Variants.Should().HaveCount(2);
        viewModel.VisibleChannels[0].Variants.Should().OnlyContain(item => item.Group == "Spain");
        viewModel.VisibleChannels[1].Group.Should().Be("Regionales");
        viewModel.VisibleChannels[1].Variants.Should().HaveCount(2);
        viewModel.VisibleChannels[1].Variants.Should().OnlyContain(item => item.Group == "Regionales");
    }

    [Fact]
    public async Task Should_GroupByTvgId_When_TvgIdIsPresent()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "La 1 HD", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, "LA 1 ES", null),
            TestCatalog.Entry(2, "La 1 FHD", MovieUri, null, "Spain", AmiIptvParser.ContentKind.Live, "LA 1 ES", null),
            TestCatalog.Entry(3, "La 2 HD", SportUri, null, "Spain", AmiIptvParser.ContentKind.Live, "LA 2 ES", null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().HaveCount(2);
        viewModel.VisibleChannels[0].Title.Should().Be("La 1 HD");
        viewModel.VisibleChannels[0].Variants.Should().HaveCount(2);
    }

    [Fact]
    public async Task Should_ShowAllVariants_When_GroupChannelsIsDisabled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "La 1 HD 1080", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "La 1 HD", MovieUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(false);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().HaveCount(2);
        viewModel.VisibleChannels.Should().OnlyContain(item => item.Variants == null);
    }

    // Pautas 77 y 79: las películas «() [ES]» sin título real no se
    // muestran ni repetidas ni agrupadas, y su grupo tampoco sale.
    [Fact]
    public async Task Should_OmitUntitledMovies_When_TitleIsOnlyMarkers()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "() [ES]", new Uri("https://example.test/sin-titulo-1.mp4"), null, "VOD Spain", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(2, "() [ES]", new Uri("https://example.test/sin-titulo-2.mp4"), null, "VOD Spain", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(3, "() [ES]", new Uri("https://example.test/sin-titulo-3.mp4"), null, "VOD Spain", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(4, "Zorro (2024) [ES]", MovieUri, null, "Cine", AmiIptvParser.ContentKind.Movie, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        (IReadOnlyList<ChannelItemViewModel> items, int total) =
            viewModel.QueryMoviesWindow(null, null, 0, 40);

        total.Should().Be(1);
        items.Should().ContainSingle(item => item.Title == "Zorro (2024) [ES]");
        viewModel.MovieGroupNames().Should().Equal("Cine");
        viewModel.GroupNames.Should().NotContain("VOD Spain");
        viewModel.FindItemByStreamUrl(new Uri("https://example.test/sin-titulo-1.mp4"))
            .Should().BeNull();
    }

    // Pauta 78: las películas nunca se agrupan ni tienen variantes,
    // aunque se repita el título y la agrupación esté activada; cada
    // entrada es suya y la ficha no ofrece selector.
    [Fact]
    public async Task Should_NotGroupMovies_When_SameMovieTitleRepeats()
    {
        var secondUri = new Uri("https://example.test/zorro-2.mp4");
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "Zorro (2024) [ES]", MovieUri, null, "Cine", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(2, "Zorro (2024) [ES]", secondUri, null, "Cine", AmiIptvParser.ContentKind.Movie, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().HaveCount(2);
        viewModel.VisibleChannels.Should().OnlyContain(item => item.Variants == null);
        viewModel.FindItemByStreamUrl(MovieUri)!.Variants.Should().BeNull();
        viewModel.FindItemByStreamUrl(secondUri)!.Variants.Should().BeNull();
    }

    // Pautas 78 y 79: los episodios no tienen variantes de un mismo
    // episodio y las series sin título real se omiten de la lista.
    [Fact]
    public async Task Should_OmitUntitledSeriesAndEpisodeVariants_When_EpisodesRepeat()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "Serie Buena S01E01", new Uri("https://example.test/buena-1.mp4"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(2, "Serie Buena S01E01 HD", new Uri("https://example.test/buena-1-hd.mp4"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(3, "() [ES] S01E01", new Uri("https://example.test/sin-titulo-s1.mp4"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(4, "() [ES]", new Uri("https://example.test/sin-titulo-canal.m3u8"), null, "General", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(5, "La 1 HD", NewsUri, null, "General", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        (IReadOnlyList<SeriesItem> series, int total) =
            viewModel.QuerySeriesWindow(null, null, 0, 40);

        total.Should().Be(1);
        series.Should().ContainSingle(item => item.Title == "Serie Buena");
        viewModel.VisibleChannels.Should().NotContain(item => item.Title == "() [ES]");
        viewModel.VisibleChannels
            .Where(item => item.Channel.Kind == DomainContentKind.Episode)
            .Should().OnlyContain(item => item.Variants == null);
        viewModel.FindItemByStreamUrl(new Uri("https://example.test/buena-1.mp4"))!
            .Variants.Should().BeNull();
    }

    [Fact]
    public async Task Should_PlayChosenVariant_When_GroupHasMultipleVariants()
    {
        var secondUri = new Uri("https://example.test/la1-hd.m3u8");
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "La 1 HD 1080", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "La 1 HD", secondUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null)));
        _variantPicker.PickVariantAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(1);
        ChannelsViewModel viewModel = CreateViewModel(loader);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel representative = viewModel.VisibleChannels[0];

        viewModel.SelectedChannel = representative;
        await WaitUntilAsync(() => _player.CurrentChannel is not null);

        _player.CurrentChannel.Should().Be(representative.Variants![1]);
        await _historyStore.Received(1).AddAsync(secondUri, Arg.Any<CancellationToken>());
        await _variantPicker.Received(1).PickVariantAsync(
            Arg.Is<IReadOnlyList<string>>(labels => labels.Count == 2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_NotPlay_When_VariantPickIsCancelled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "La 1 HD 1080", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "La 1 HD", MovieUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(3, "Sport One", SportUri, null, "Sports", AmiIptvParser.ContentKind.Live, null, null)));
        var picked = new TaskCompletionSource<int?>();
        var pickerCalled = new TaskCompletionSource();
        _variantPicker.PickVariantAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                pickerCalled.TrySetResult();
                return picked.Task;
            });
        ChannelsViewModel viewModel = CreateViewModel(loader);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel grouped = viewModel.VisibleChannels.First(channel => channel.Title == "La 1 HD 1080");
        ChannelItemViewModel sport = viewModel.VisibleChannels.First(channel => channel.Title == "Sport One");

        viewModel.SelectedChannel = grouped;
        await pickerCalled.Task;
        picked.SetResult(null);

        // Seleccionar otro canal prueba que la selección cancelada
        // terminó (guard liberado) sin reproducir el agrupado: se
        // reintenta la selección hasta que el guard se libera.
        for (int i = 0; i < 10_000 && _player.CurrentChannel != sport; i++)
        {
            viewModel.SelectedChannel = sport;
            await Task.Yield();
        }

        _player.CurrentChannel.Should().Be(sport);
        await _historyStore.Received(1).AddAsync(SportUri, Arg.Any<CancellationToken>());
        await _historyStore.DidNotReceive().AddAsync(NewsUri, Arg.Any<CancellationToken>());
        await _historyStore.DidNotReceive().AddAsync(MovieUri, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_NotShowPicker_When_GroupHasSingleVariant()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];

        viewModel.SelectedChannel = channel;
        await WaitUntilAsync(() => _player.CurrentChannel is not null);

        _player.CurrentChannel.Should().Be(channel);
        await _variantPicker.DidNotReceive().PickVariantAsync(
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_GroupNowPlaying_When_GroupChannelsIsEnabled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "La 1 HD 1080", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "La 1 HD", MovieUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(3, "Antena 3 HD", SportUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        // Pauta 71: los carruseles se construyen diferidos tras entrar.
        await viewModel.WhenCarouselsBuiltAsync();

        // «La 1 HD 1080» y «La 1 HD» son una sola tarjeta en Ahora TV.
        viewModel.NowPlayingItems.Should().HaveCount(2);
        viewModel.NowPlayingItems[0].Title.Should().Be("La 1 HD 1080");
        viewModel.NowPlayingItems[0].Variants.Should().HaveCount(2);
        viewModel.NowPlayingItems[1].Title.Should().Be("Antena 3 HD");
        viewModel.NowPlayingItems[1].Variants.Should().BeNull();
    }

    [Fact]
    public async Task Should_NotGroupNowPlaying_When_GroupChannelsIsDisabled()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "La 1 HD 1080", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "La 1 HD", MovieUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(false);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        // Pauta 71: los carruseles se construyen diferidos tras entrar.
        await viewModel.WhenCarouselsBuiltAsync();

        viewModel.NowPlayingItems.Should().HaveCount(2);
        viewModel.NowPlayingItems.Should().OnlyContain(item => item.Variants == null);
    }

    [Fact]
    public async Task Should_PickVariant_When_GroupedNowPlayingItemIsPlayedInline()
    {
        var secondUri = new Uri("https://example.test/la1-hd.m3u8");
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "La 1 HD 1080", NewsUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "La 1 HD", secondUri, null, "Spain", AmiIptvParser.ContentKind.Live, null, null)));
        _variantPicker.PickVariantAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(1);
        ChannelsViewModel viewModel = CreateViewModel(loader);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        // Pauta 71: los carruseles se construyen diferidos tras entrar.
        await viewModel.WhenCarouselsBuiltAsync();
        ChannelItemViewModel representative = viewModel.NowPlayingItems.Should().ContainSingle().Subject;

        viewModel.PlayInlineCommand.Execute(representative);

        viewModel.InlineChannel.Should().Be(representative.Variants![1]);
        await _variantPicker.Received(1).PickVariantAsync(
            Arg.Is<IReadOnlyList<string>>(labels => labels.Count == 2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_SortMoviesAlphabetically_When_MoviesWindowIsQueried()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ParsedWith(
            TestCatalog.Entry(1, "Zorro", NewsUri, null, "Cine", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(2, "Águila", MovieUri, null, "Cine", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(3, "banana", SportUri, null, "Comedia", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(4, "Casa", PlaylistUri, null, "Comedia", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(5, "News One", new Uri("https://example.test/news.m3u8"), null, "News", AmiIptvParser.ContentKind.Live, null, null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        // Todas: orden alfabético sin distinguir mayúsculas ni tildes.
        viewModel.QueryMoviesWindow(null, null, 0, 40).Items.Select(item => item.Title)
            .Should().ContainInOrder("Águila", "banana", "Casa", "Zorro");
        viewModel.QueryMoviesWindow("Todos", null, 0, 40).Items.Select(item => item.Title)
            .Should().ContainInOrder("Águila", "banana", "Casa", "Zorro");
        // Dentro de cada grupo: también alfabético.
        viewModel.QueryMoviesWindow("Comedia", null, 0, 40).Items.Select(item => item.Title)
            .Should().ContainInOrder("banana", "Casa");
        viewModel.MovieGroupNames().Should().ContainInOrder("Cine", "Comedia");
    }

    [Theory]
    [InlineData(nameof(ChannelsViewModel.EnterHomeTabAsync))]
    [InlineData(nameof(ChannelsViewModel.EnterChannelsTabAsync))]
    [InlineData(nameof(ChannelsViewModel.EnterFavouritesTabAsync))]
    [InlineData(nameof(ChannelsViewModel.EnterMoviesTabAsync))]
    [InlineData(nameof(ChannelsViewModel.EnterSeriesTabAsync))]
    public async Task Should_ShowSpinner_When_EnteringTab(string enterMethod)
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        Func<CancellationToken, Task> enter = enterMethod switch
        {
            nameof(ChannelsViewModel.EnterHomeTabAsync) => viewModel.EnterHomeTabAsync,
            nameof(ChannelsViewModel.EnterChannelsTabAsync) => viewModel.EnterChannelsTabAsync,
            nameof(ChannelsViewModel.EnterFavouritesTabAsync) => viewModel.EnterFavouritesTabAsync,
            nameof(ChannelsViewModel.EnterMoviesTabAsync) => viewModel.EnterMoviesTabAsync,
            nameof(ChannelsViewModel.EnterSeriesTabAsync) => viewModel.EnterSeriesTabAsync,
            _ => throw new InvalidOperationException($"Unknown tab entry: {enterMethod}"),
        };

        // Transiciones del spinner, sin carrera contra la continuación
        // de la entrada en otro hilo.
        var busyStates = new List<bool>();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.IsBusy))
            {
                busyStates.Add(viewModel.IsBusy);
            }
        };

        await enter(TestContext.Current.CancellationToken);

        // El spinner estuvo activo durante la preparación, aunque la
        // vista ya esté cacheada, y se baja al terminar.
        busyStates.Should().Contain(true);
        viewModel.IsBusy.Should().BeFalse();
    }

    // Pauta 70: solo se crean los objetos de la ventana visible más la
    // siguiente (20+20); el resto de la lista no se materializa.
    [Fact]
    public async Task Should_CreateOnlyFirstWindow_When_ListHasMoreThanOneWindow()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ManyChannels(5000));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        // Pauta 71: los carruseles se construyen diferidos tras entrar.
        await viewModel.WhenCarouselsBuiltAsync();

        viewModel.ChannelCount.Should().Be(5000);
        viewModel.VisibleChannels.Should().HaveCount(ChannelsViewModel.WindowSize);
        viewModel.VisibleChannels[0].Title.Should().Be("Canal 01");
        viewModel.VisibleChannels[39].Title.Should().Be("Canal 40");
        viewModel.NowPlayingItems.Should().HaveCountLessThanOrEqualTo(20);
    }

    [Fact]
    public async Task Should_LoadNextWindows_When_LoadMoreIsInvoked()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ManyChannels(85));
        ChannelsViewModel viewModel = CreateViewModel(loader);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        await viewModel.LoadMoreCommand.ExecuteAsync(null);

        viewModel.VisibleChannels.Should().HaveCount(80);
        viewModel.VisibleChannels[79].Title.Should().Be("Canal 80");

        await viewModel.LoadMoreCommand.ExecuteAsync(null);

        viewModel.VisibleChannels.Should().HaveCount(85);

        await viewModel.LoadMoreCommand.ExecuteAsync(null);

        viewModel.VisibleChannels.Should().HaveCount(85);
    }

    [Fact]
    public async Task Should_ResetToFirstPage_When_FilterChangesAfterLoadingMore()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ManyChannels(45));
        ChannelsViewModel viewModel = CreateViewModel(loader);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.LoadMoreCommand.ExecuteAsync(null);

        viewModel.SearchText = "Canal 01";
        await viewModel.WhenFilterAppliedAsync();

        viewModel.VisibleChannels.Should().ContainSingle(item => item.Title == "Canal 01");
    }

    [Fact]
    public async Task Should_NotRebuildVisibleChannels_When_ApplyFilterIsInvokedWithoutChanges()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        int changes = 0;
        ((INotifyCollectionChanged)viewModel.VisibleChannels).CollectionChanged += (_, _) => changes++;

        viewModel.ApplyFilterCommand.Execute(null);
        await viewModel.WhenFilterAppliedAsync();

        changes.Should().Be(0);
    }

    [Fact]
    public async Task Should_RebuildVisibleChannelsOnce_When_ResetFilterIsCalled()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        viewModel.FilterKind = DomainContentKind.Movie;
        viewModel.SearchText = "movie";
        viewModel.SelectedGroupName = "Movies";
        await viewModel.WhenFilterAppliedAsync();
        int resets = 0;
        ((INotifyCollectionChanged)viewModel.VisibleChannels).CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                resets++;
            }
        };

        viewModel.ResetFilter();
        await viewModel.WhenFilterAppliedAsync();

        resets.Should().Be(1);
        viewModel.VisibleChannels.Should().HaveCount(3);
    }

    [Fact]
    public async Task Should_NotReloadPlaylist_When_ChangingTabs()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(SampleCatalog());
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.EnterChannelsTabAsync(TestContext.Current.CancellationToken);
        await viewModel.EnterHomeTabAsync(TestContext.Current.CancellationToken);
        await viewModel.EnterMoviesTabAsync(TestContext.Current.CancellationToken);

        await loader.Received(1).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
    }

    // Pauta 46: si la primera carga falla (p. ej. un fallo transitorio
    // de red, que PlaylistService convierte en Result.Failure), la
    // siguiente entrada en una pestaña tiene que reintentarlo en vez de
    // quedarse vacía para siempre en la sesión.
    [Fact]
    public async Task Should_RetryLoad_When_InitializeFailsWithDownloadErrorThenCalledAgain()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        int attempts = 0;
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            attempts++;
            return attempts == 1
                ? throw new HttpRequestException("boom")
                : SampleCatalog();
        });
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        viewModel.ChannelCount.Should().Be(0);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.ErrorMessage.Should().BeNull();
        viewModel.ChannelCount.Should().Be(3);
        await loader.Received(2).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
    }

    // Pauta 46: lo mismo cuando la excepción escapa del servicio de
    // listas (no es un fallo de descarga conocido) y la recoge el
    // control de errores de LoadAsync.
    [Fact]
    public async Task Should_RetryLoad_When_InitializeThrowsThenCalledAgain()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        int attempts = 0;
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            attempts++;
            return attempts == 1
                ? throw new InvalidOperationException("boom")
                : SampleCatalog();
        });
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        viewModel.ChannelCount.Should().Be(0);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.ErrorMessage.Should().BeNull();
        viewModel.ChannelCount.Should().Be(3);
        await loader.Received(2).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
    }

    // Pauta 53: con la caché vigente (menos de 5 h) no se descarga la
    // lista al arrancar: se usa la copia cacheada.
    [Fact]
    public async Task Should_UseCachedPlaylist_When_CacheIsFresh()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        IPlaylistCacheStore cacheStore = CacheStoreReturning(CachedCatalog(FixedNow));
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        ChannelsViewModel viewModel = CreateViewModel(loader, cacheStore);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        _ = loader.DidNotReceive().LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
        await cacheStore.DidNotReceive().SaveAsync(Arg.Any<Uri>(), Arg.Any<PlaylistCatalog>(), Arg.Any<CancellationToken>());
        viewModel.ErrorMessage.Should().BeNull();
        viewModel.ChannelCount.Should().Be(3);
        viewModel.VisibleChannels[0].Title.Should().Be("News One");
    }

    // Pautas 53 y 61: con la caché caducada (más de 5 h) el arranque
    // entra con la copia local sin esperar a descargar, y la descarga
    // se hace en segundo plano: al terminar se guarda la copia nueva
    // y se aplica.
    [Fact]
    public async Task Should_DownloadPlaylistInBackground_When_CacheIsStale()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        IPlaylistCacheStore cacheStore = CacheStoreReturning(CachedCatalog(FixedNow.AddHours(-6)));
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        var download = new TaskCompletionSource<PlaylistCatalog>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(download.Task);
        ChannelsViewModel viewModel = CreateViewModel(loader, cacheStore);

        // La inicialización termina con la copia local aunque la
        // descarga siga en curso: el arranque no espera a la red.
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.ErrorMessage.Should().BeNull();
        viewModel.ChannelCount.Should().Be(3);
        viewModel.VisibleChannels[0].Title.Should().Be("News One");

        download.SetResult(TestCatalog.Catalog(
            PlaylistCatalogOptions.Default,
            FixedNow,
            TestCatalog.Entry(1, "News One", NewsUri, null, "News", AmiIptvParser.ContentKind.Live, null, null)));
        await viewModel.WhenPlaylistRefreshedAsync();

        await loader.Received(1).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
        await cacheStore.Received(1).SaveAsync(
            PlaylistUri,
            Arg.Is<PlaylistCatalog>(catalog => catalog.LoadedAt == FixedNow),
            Arg.Any<CancellationToken>());
        viewModel.ErrorMessage.Should().BeNull();
        viewModel.VisibleChannels.Should().ContainSingle().Which.Title.Should().Be("News One");
    }

    // Pautas 53 y 61: con «refrescar al arrancar» activado se entra
    // con la copia local y la descarga va en segundo plano, aunque la
    // caché esté vigente.
    [Fact]
    public async Task Should_DownloadPlaylistInBackground_When_RefreshOnStartupIsEnabled()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        IPlaylistCacheStore cacheStore = CacheStoreReturning(CachedCatalog(FixedNow));
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(ReloadedCatalog());
        ChannelsViewModel viewModel = CreateViewModel(loader, cacheStore, refreshPlaylistOnStartup: true);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenPlaylistRefreshedAsync();

        await loader.Received(1).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
        viewModel.ErrorMessage.Should().BeNull();
        viewModel.VisibleChannels.Should().ContainSingle();
    }

    // Pauta 53: sin copia local de la lista activa se descarga (la
    // copia es por lista: la de otra lista no vale, pauta 67).
    [Fact]
    public async Task Should_DownloadPlaylist_When_ThereIsNoCacheForTheActiveList()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        IPlaylistCacheStore cacheStore = CacheStoreReturning(null);
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(SampleCatalog());
        ChannelsViewModel viewModel = CreateViewModel(loader, cacheStore);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        await loader.Received(1).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
        viewModel.ErrorMessage.Should().BeNull();
        viewModel.ChannelCount.Should().Be(3);
    }

    // Pauta 67: cada lista guardada tiene su copia local; al cambiar
    // de lista activa se entra con la copia de esa lista, sin
    // descargar nada (antes solo había copia de la activa y cambiar
    // descargaba la otra entera, con HTTP 429 del servidor).
    [Fact]
    public async Task Should_UseEachPlaylistCopyWithoutDownloading_When_ActivePlaylistChanges()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        var otherUri = new Uri("https://example.com/other.m3u");
        var other = new SavedPlaylist("other-id", "Other", otherUri, "Agent", 30, null);
        PlaylistCatalog otherCached = TestCatalog.Catalog(
            PlaylistCatalogOptions.Default,
            FixedNow,
            TestCatalog.Entry(1, "Other One", NewsUri, null, "Other", AmiIptvParser.ContentKind.Live, null, null));
        IPlaylistCacheStore cacheStore = Substitute.For<IPlaylistCacheStore>();
        cacheStore.GetAsync(PlaylistUri, Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(CachedCatalog(FixedNow));
        cacheStore.GetAsync(otherUri, Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(otherCached);
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        ChannelsViewModel viewModel = CreateViewModel(loader, cacheStore);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.ChannelCount.Should().Be(3);
        viewModel.ActivePlaylistId.Should().Be(Saved.Id);
        viewModel.ChannelCount.Should().Be(3);

        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(other);
        await viewModel.ReloadAsync(TestContext.Current.CancellationToken);

        _ = loader.DidNotReceive().LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
        viewModel.ErrorMessage.Should().BeNull();
        viewModel.VisibleChannels.Should().ContainSingle().Which.Title.Should().Be("Other One");
        viewModel.ActivePlaylistId.Should().Be(other.Id);
        viewModel.ChannelCount.Should().Be(1);
    }

    // Pauta 61: si la actualización en segundo plano falla habiendo
    // copia local (aunque esté caducada), se sigue con la copia sin
    // error en pantalla y sin volver a cargar al entrar en otra
    // sección: nada de pantalla de error en el arranque ni de doble
    // carga al continuar.
    [Fact]
    public async Task Should_KeepCachedPlaylistWithoutError_When_BackgroundRefreshFails()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        IPlaylistCacheStore cacheStore = CacheStoreReturning(CachedCatalog(FixedNow.AddHours(-6)));
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns<PlaylistCatalog>(_ => throw new HttpRequestException("boom"));
        ChannelsViewModel viewModel = CreateViewModel(loader, cacheStore);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenPlaylistRefreshedAsync();

        viewModel.ErrorMessage.Should().BeNull();
        viewModel.ChannelCount.Should().Be(3);

        // Entrar en otra sección no vuelve a descargar lo mismo.
        await viewModel.EnterChannelsTabAsync(TestContext.Current.CancellationToken);

        viewModel.ErrorMessage.Should().BeNull();
        viewModel.ChannelCount.Should().Be(3);
        await loader.Received(1).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
    }

    // Pauta 61: el refresco forzado («Refrescar lista ahora») sí
    // descarga bloqueando, y si falla habiendo copia se muestra el
    // error y se sigue con la copia, sin redescargar al cambiar de
    // sección.
    [Fact]
    public async Task Should_KeepCachedPlaylist_When_ForcedRefreshFails()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        IPlaylistCacheStore cacheStore = CacheStoreReturning(CachedCatalog(FixedNow));
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns<PlaylistCatalog>(_ => throw new HttpRequestException("boom"));
        ChannelsViewModel viewModel = CreateViewModel(loader, cacheStore);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.RefreshPlaylistAsync(TestContext.Current.CancellationToken);

        viewModel.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        viewModel.ChannelCount.Should().Be(3);

        await viewModel.EnterChannelsTabAsync(TestContext.Current.CancellationToken);

        await loader.Received(1).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
    }

    // Pauta 53: el refresco forzado descarga aunque la caché esté vigente.
    [Fact]
    public async Task Should_DownloadPlaylist_When_RefreshIsForced()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        IPlaylistCacheStore cacheStore = CacheStoreReturning(CachedCatalog(FixedNow));
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(SampleCatalog());
        ChannelsViewModel viewModel = CreateViewModel(loader, cacheStore);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        _ = loader.DidNotReceive().LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
        viewModel.ChannelCount.Should().Be(3);

        await viewModel.RefreshPlaylistAsync(TestContext.Current.CancellationToken);

        await loader.Received(1).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
        viewModel.ErrorMessage.Should().BeNull();
        viewModel.ChannelCount.Should().Be(3);
    }

    // Pauta 69: cada lista usa su copia de la guía; al cambiar de
    // lista activa se enriquece con la EPG de esa lista y, si la copia
    // está vigente, no se descarga nada.
    [Fact]
    public async Task Should_UseEachPlaylistGuideWithoutDownloading_When_ActivePlaylistChanges()
    {
        _timeProvider = new FakeTimeProvider(FixedNow);
        var otherUri = new Uri("https://example.com/other.m3u");
        var other = new SavedPlaylist("other-id", "Other", otherUri, "Agent", 30, null);
        EpgGuide GuideFor(string channelId, string title) => new(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                [channelId] =
                [
                    new EpgProgramme(
                        channelId,
                        title,
                        FixedNow.AddHours(-1),
                        FixedNow.AddHours(1),
                        null,
                        null,
                        null),
                ],
            },
            FixedNow);
        _epgService.GetCachedGuideAsync(
                Arg.Is<SavedPlaylist>(playlist => playlist.Id == Saved.Id),
                Arg.Any<CancellationToken>())
            .Returns(GuideFor("news.one", "Telediario"));
        _epgService.GetCachedGuideAsync(
                Arg.Is<SavedPlaylist>(playlist => playlist.Id == other.Id),
                Arg.Any<CancellationToken>())
            .Returns(GuideFor("other.one", "Noticias de la otra"));
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Uri>() == otherUri
                ? ParsedWith(TestCatalog.Entry(1, "Other One", NewsUri, null, "Other", AmiIptvParser.ContentKind.Live, "other.one", null))
                : ParsedWith(TestCatalog.Entry(1, "News One", NewsUri, null, "News", AmiIptvParser.ContentKind.Live, "news.one", null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        viewModel.VisibleChannels.Should().ContainSingle()
            .Which.CurrentProgrammeTitle.Should().Be("Telediario");

        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(other);
        await viewModel.ReloadAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();

        viewModel.VisibleChannels.Should().ContainSingle()
            .Which.CurrentProgrammeTitle.Should().Be("Noticias de la otra");
        await _epgService.DidNotReceive().RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
    }

    // Pauta 70: en Favoritos también solo se crea la primera ventana.
    [Fact]
    public async Task Should_CreateOnlyFirstWindow_When_ThereAreManyFavourites()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(ManyChannels(5000));
        ChannelsViewModel viewModel = CreateViewModel(loader);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns(
            Enumerable.Range(1, 5000)
                .Select(i => new Uri($"https://example.test/canal-{i:00}.m3u8"))
                .ToList());
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        await viewModel.EnterFavouritesTabAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenFilterAppliedAsync();

        viewModel.VisibleChannels.Should().HaveCount(ChannelsViewModel.WindowSize);

        await viewModel.LoadMoreCommand.ExecuteAsync(null);

        viewModel.VisibleChannels.Should().HaveCount(80);
    }

    // La librería no resuelve las URL relativas de las entradas: el
    // item de la fila las resuelve contra la URL de la lista, para que
    // favoritos, historial y reproducción sigan con URL absoluta.
    [Fact]
    public async Task Should_ResolveRelativeEntryUrl_When_CreatingTheRowItem()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(ParsedWith(TestCatalog.Entry(
                1,
                "News One",
                new Uri("news-one.m3u8", UriKind.Relative),
                null,
                "News",
                AmiIptvParser.ContentKind.Live,
                null,
                null)));
        ChannelsViewModel viewModel = CreateViewModel(loader);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleChannels.Should().ContainSingle()
            .Which.Channel.StreamUrl.Should().Be(new Uri("https://example.com/news-one.m3u8"));
    }

    private static IPlaylistCacheStore CacheStoreReturning(PlaylistCatalog? cached)
    {
        IPlaylistCacheStore store = Substitute.For<IPlaylistCacheStore>();
        store.GetAsync(Arg.Any<Uri>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>()).Returns(cached);
        return store;
    }

    // Copia local de la lista activa tal como la devuelve el almacén:
    // el catálogo de la librería con su fecha de carga.
    private static PlaylistCatalog CachedCatalog(DateTimeOffset loadedAt) =>
        TestCatalog.Catalog(
            PlaylistCatalogOptions.Default,
            loadedAt,
            TestCatalog.Entry(1, "News One", NewsUri, null, "News", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "Movie One", MovieUri, null, "Movies", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(3, "Sport One", SportUri, null, "Sports", AmiIptvParser.ContentKind.Live, null, null));

    private static PlaylistCatalog ParsedWith(params PlaylistEntry[] entries) =>
        TestCatalog.Catalog(entries);

    private static PlaylistCatalog ManyChannels(int count)
    {
        var entries = new List<PlaylistEntry>(count);
        for (int i = 1; i <= count; i++)
        {
            entries.Add(TestCatalog.Entry(i, $"Canal {i:00}", new Uri($"https://example.test/canal-{i:00}.m3u8"), null, "Spain", AmiIptvParser.ContentKind.Live, null, null));
        }

        return TestCatalog.Catalog(entries.ToArray());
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

    // Espera acotada por condición para el camino fire-and-forget de
    // selección: sin reloj de pared, solo cede el hilo; si la
    // condición no se cumple, el test falla en vez de seguir a ciegas.
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 10_000; i++)
        {
            if (condition())
            {
                return;
            }

            await Task.Yield();
        }

        throw new TimeoutException("La condición esperada no se cumplió.");
    }

    // Pauta 59: al cambiar la búsqueda, IsBusy se activa en el acto
    // (para que el overlay se pinte) y se baja cuando el refiltro
    // asíncrono ha aplicado el resultado.
    [Fact]
    public async Task Should_ShowSpinnerWhileFiltering_When_SearchTextChanges()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        viewModel.IsBusy.Should().BeFalse();

        var busyStates = new List<bool>();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.IsBusy))
            {
                busyStates.Add(viewModel.IsBusy);
            }
        };

        viewModel.SearchText = "news";
        await viewModel.WhenFilterAppliedAsync();

        busyStates.Should().Contain(true);
        viewModel.IsBusy.Should().BeFalse();
        viewModel.VisibleChannels.Should().ContainSingle(item => item.Title == "News One");
    }

    // Pauta 59: dos cambios de filtro seguidos dejan aplicado solo el
    // último; el resultado del primero se descarta por secuencia.
    [Fact]
    public async Task Should_ApplyOnlyLatestFilter_When_SearchTextChangesTwiceInARow()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.SearchText = "news";
        viewModel.SearchText = "sport";
        await viewModel.WhenFilterAppliedAsync();

        viewModel.VisibleChannels.Should().ContainSingle(item => item.Title == "Sport One");
        viewModel.IsBusy.Should().BeFalse();
    }

    // Pauta 59: cambiar de grupo también muestra spinner y aplica el
    // grupo pedido al terminar el refiltro asíncrono.
    [Fact]
    public async Task Should_ShowSpinnerWhileFiltering_When_SelectedGroupNameChanges()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        var busyStates = new List<bool>();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.IsBusy))
            {
                busyStates.Add(viewModel.IsBusy);
            }
        };

        viewModel.SelectedGroupName = "Sports";
        await viewModel.WhenFilterAppliedAsync();

        busyStates.Should().Contain(true);
        viewModel.IsBusy.Should().BeFalse();
        viewModel.VisibleChannels.Should().ContainSingle(item => item.Title == "Sport One");
    }

    [Fact]
    public async Task Should_RefreshFavouriteAndProgramme_When_CreatedItemStateIsRefreshed()
    {
        ChannelsViewModel viewModel = CreateViewModel();
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.WhenEpgEnrichedAsync();
        ChannelItemViewModel sport = viewModel.VisibleChannels.First(item => item.Title == "Sport One");
        sport.IsFavourite = false;
        sport.CurrentProgrammeTitle = "Programa viejo";
        sport.CurrentProgrammeStart = FixedNow;
        sport.CurrentProgrammeEnd = FixedNow.AddHours(1);
        sport.CurrentProgrammeDescription = "Descripción vieja";

        viewModel.RefreshCreatedItemState(sport);

        sport.IsFavourite.Should().BeTrue();
        sport.CurrentProgrammeTitle.Should().BeNull();
        sport.CurrentProgrammeStart.Should().BeNull();
        sport.CurrentProgrammeEnd.Should().BeNull();
        sport.CurrentProgrammeDescription.Should().BeNull();
    }
}
