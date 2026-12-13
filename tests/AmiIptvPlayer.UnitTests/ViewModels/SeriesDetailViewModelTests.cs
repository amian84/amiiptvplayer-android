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

namespace AmiIptvPlayer.UnitTests.ViewModels;

public sealed class SeriesDetailViewModelTests
{
    private static readonly Uri EpisodeOneUri = new("https://example.test/s1e1.m3u8");
    private static readonly Uri EpisodeTwoUri = new("https://example.test/s1e2.m3u8");
    private static readonly Uri EpisodeThreeUri = new("https://example.test/s2e1.m3u8");
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, null);

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IEpgService _epgService = Substitute.For<IEpgService>();
    private readonly IEpgMatchStore _epgMatchStore = Substitute.For<IEpgMatchStore>();
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
    private readonly IChannelVariantPicker _variantPicker = Substitute.For<IChannelVariantPicker>();

    private async Task<ChannelsViewModel> CreateChannelsViewModelAsync(params PlaylistEntry[] entries)
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(TestCatalog.Catalog(entries.Length > 0 ? entries :
            [
                TestCatalog.Entry(1, "Sausage Party: Foodtopia (2024) S01E01", EpisodeOneUri, "https://example.test/sausage.png", "Series", AmiIptvParser.ContentKind.Episode, null, null),
                TestCatalog.Entry(2, "Sausage Party: Foodtopia (2024) S01E02", EpisodeTwoUri, "https://example.test/sausage.png", "Series", AmiIptvParser.ContentKind.Episode, null, null),
                TestCatalog.Entry(3, "Sausage Party: Foodtopia (2024) S02E01", EpisodeThreeUri, "https://example.test/sausage.png", "Series", AmiIptvParser.ContentKind.Episode, null, null),
            ]));
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        var playbackCoordinator = new PlaybackCoordinator();
        var player = new PlayerViewModel(playbackCoordinator, NullLogger<PlayerViewModel>.Instance);
        var channels = new ChannelsViewModel(new ChannelsViewModelDependencies(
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
        await channels.InitializeAsync(TestContext.Current.CancellationToken);
        return channels;
    }

    [Fact]
    public async Task Should_LoadSeasonsAndEpisodes_When_SeriesKeyExists()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);

        detail.LoadSeries(channels.QuerySeriesWindow(null, null, 0, 40).Items[0].Key);

        detail.Title.Should().Be("Sausage Party: Foodtopia");
        detail.LogoUrl.Should().Be("https://example.test/sausage.png");
        detail.EpisodeCount.Should().Be(3);
        detail.SeasonCount.Should().Be(2);
        detail.Summary.Should().Be("3 episodios · 2 temporadas");
        detail.HasNoSeasons.Should().BeFalse();
        detail.Seasons.Should().HaveCount(2);
        // Carga perezosa: sin expandir no hay items de episodios.
        detail.Seasons.Should().OnlyContain(season => season.Episodes.Count == 0);
        await detail.LoadSeasonEpisodesAsync(detail.Seasons[0]);
        await detail.LoadSeasonEpisodesAsync(detail.Seasons[1]);
        detail.Seasons[0].Label.Should().Be("Temporada 1");
        detail.Seasons[0].Episodes.Select(item => item.Title).Should().ContainInOrder(
            "Sausage Party: Foodtopia (2024) S01E01",
            "Sausage Party: Foodtopia (2024) S01E02");
        detail.Seasons[1].Label.Should().Be("Temporada 2");
        detail.Seasons[1].Episodes.Should().ContainSingle(item => item.Title == "Sausage Party: Foodtopia (2024) S02E01");
        detail.Seasons[0].Episodes[0].ShowInfoCommand.Should().NotBeNull();
    }

    // Pautas 78 y 79: el mismo episodio repetido sale una sola vez,
    // sin variantes, y los episodios sin título real se omiten.
    [Fact]
    public async Task Should_ShowEpisodeOnce_When_SameEpisodeRepeatsAsVariant()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync(
            TestCatalog.Entry(1, "Serie Buena S01E01", EpisodeOneUri, null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(2, "Serie Buena S01E01 HD", EpisodeTwoUri, null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(3, "Serie Buena S01E02", EpisodeThreeUri, null, "Series", AmiIptvParser.ContentKind.Episode, null, null));
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);

        detail.LoadSeries(channels.QuerySeriesWindow(null, null, 0, 40).Items[0].Key);

        detail.EpisodeCount.Should().Be(2);
        detail.Seasons.Should().ContainSingle();
        await detail.LoadSeasonEpisodesAsync(detail.Seasons[0]);
        detail.Seasons[0].Episodes.Select(item => item.Title)
            .Should().Equal("Serie Buena S01E01", "Serie Buena S01E02");
        detail.Seasons[0].Episodes.Should().OnlyContain(item => item.Variants == null);
    }

    [Fact]
    public async Task Should_ShowNoSeasons_When_SeriesKeyIsUnknown()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);

        detail.LoadSeries("no-existe");

        detail.Title.Should().BeEmpty();
        detail.HasNoSeasons.Should().BeTrue();
        detail.Seasons.Should().BeEmpty();
        detail.ErrorMessage.Should().Be("No se encontró la serie.");
    }

    [Fact]
    public async Task Should_ShowNoSeasons_When_SeriesKeyIsEmpty()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);

        detail.LoadSeries(null);

        detail.HasNoSeasons.Should().BeTrue();
        detail.Seasons.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_ShowSpinner_When_LoadingSeriesAsync()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);

        var busyStates = new List<bool>();
        detail.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(detail.IsBusy))
            {
                busyStates.Add(detail.IsBusy);
            }
        };

        await detail.LoadSeriesAsync(channels.QuerySeriesWindow(null, null, 0, 40).Items[0].Key);

        busyStates.Should().Contain(true);
        detail.IsBusy.Should().BeFalse();
        detail.Title.Should().Be("Sausage Party: Foodtopia");
    }

    [Fact]
    public async Task Should_StartCollapsed_When_SeriesIsLoaded()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);

        detail.LoadSeries(channels.QuerySeriesWindow(null, null, 0, 40).Items[0].Key);

        // Pauta 33: las temporadas salen colapsadas por defecto.
        detail.Seasons.Should().HaveCount(2);
        detail.Seasons.Should().OnlyContain(season => !season.IsExpanded);
        detail.Seasons.Should().OnlyContain(season => season.ExpandGlyph == "▸");
    }

    [Fact]
    public async Task Should_ExpandAndCollapse_When_ToggleExpandedCommandIsExecuted()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);
        detail.LoadSeries(channels.QuerySeriesWindow(null, null, 0, 40).Items[0].Key);

        detail.Seasons[0].ToggleExpandedCommand.Execute(null);

        detail.Seasons[0].IsExpanded.Should().BeTrue();
        detail.Seasons[0].ExpandGlyph.Should().Be("▾");
        detail.Seasons[1].IsExpanded.Should().BeFalse();

        detail.Seasons[0].ToggleExpandedCommand.Execute(null);

        detail.Seasons[0].IsExpanded.Should().BeFalse();
        detail.Seasons[0].ExpandGlyph.Should().Be("▸");
    }

    [Theory]
    [InlineData(1, 1, "1 episodio · 1 temporada")]
    [InlineData(1, 2, "1 episodio · 2 temporadas")]
    [InlineData(3, 2, "3 episodios · 2 temporadas")]
    public void Should_BuildSummary_When_CountsAreGiven(int episodeCount, int seasonCount, string expected) =>
        SeriesDetailViewModel.BuildSummary(episodeCount, seasonCount).Should().Be(expected);

    [Fact]
    public void Should_Throw_When_BuildSummaryCountsAreNegative()
    {
        Action negativeEpisodes = () => SeriesDetailViewModel.BuildSummary(-1, 1);
        Action negativeSeasons = () => SeriesDetailViewModel.BuildSummary(1, -1);

        negativeEpisodes.Should().Throw<ArgumentOutOfRangeException>();
        negativeSeasons.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task Should_LoadOnlyExpandedSeasonEpisodes_When_SeasonIsExpanded()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);
        await detail.LoadSeriesAsync(channels.QuerySeriesWindow(null, null, 0, 40).Items[0].Key);

        detail.Seasons.Should().OnlyContain(season => season.Episodes.Count == 0);

        detail.Seasons[1].ToggleExpandedCommand.Execute(null);
        await detail.LoadSeasonEpisodesAsync(detail.Seasons[1]);

        detail.Seasons[1].Episodes.Should().ContainSingle();
        detail.Seasons[0].Episodes.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_UpdateFavouriteStar_When_WrappedEpisodeIsToggled()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);
        detail.LoadSeries(channels.QuerySeriesWindow(null, null, 0, 40).Items[0].Key);
        await detail.LoadSeasonEpisodesAsync(detail.Seasons[0]);
        ChannelItemViewModel episode = detail.Seasons[0].Episodes[0];

        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)episode.ToggleFavouriteCommand)
            .ExecuteAsync(episode);

        episode.IsFavourite.Should().BeTrue();
        episode.FavouriteStarGlyph.Should().Be("★");
    }

    [Fact]
    public async Task Should_ClearStaleError_When_LoadSeriesSucceeds()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance)
        {
            ErrorMessage = "Error anterior que ya no vale.",
        };

        await detail.LoadSeriesAsync(channels.QuerySeriesWindow(null, null, 0, 40).Items[0].Key);

        detail.ErrorMessage.Should().BeNull();
        detail.IsBusy.Should().BeFalse();
        detail.Title.Should().Be("Sausage Party: Foodtopia");
    }
}
