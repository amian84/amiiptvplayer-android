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

public sealed class SeriesListViewModelTests
{
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");
    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, true, null);

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IEpgService _epgService = Substitute.For<IEpgService>();
    private readonly IEpgMatchStore _epgMatchStore = Substitute.For<IEpgMatchStore>();
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
    private readonly IChannelVariantPicker _variantPicker = Substitute.For<IChannelVariantPicker>();

    private SeriesListViewModel CreateViewModel()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ParsedPlaylist(
            [
                new ParsedPlaylistEntry(1, "Alfa S01E01", new Uri("https://example.test/alfa-s1e1.m3u8"), null, "Comedia", DomainContentKind.Episode, null, null),
                new ParsedPlaylistEntry(2, "Alfa S01E02", new Uri("https://example.test/alfa-s1e2.m3u8"), null, "Comedia", DomainContentKind.Episode, null, null),
                new ParsedPlaylistEntry(3, "Beta S01E01", new Uri("https://example.test/beta-s1e1.m3u8"), null, "Series", DomainContentKind.Episode, null, null),
                new ParsedPlaylistEntry(4, "Zeta S01E01", new Uri("https://example.test/zeta-s1e1.m3u8"), null, "Series", DomainContentKind.Episode, null, null),
                new ParsedPlaylistEntry(5, "Zeta S02E01", new Uri("https://example.test/zeta-s2e1.m3u8"), null, "Series", DomainContentKind.Episode, null, null),
                new ParsedPlaylistEntry(6, "Zorro", new Uri("https://example.test/zorro.mp4"), null, "Cine", DomainContentKind.Movie, null, null),
            ],
            ["Comedia", "Series", "Cine"],
            null));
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
        return new SeriesListViewModel(channels, NullLogger<SeriesListViewModel>.Instance);
    }

    [Fact]
    public async Task Should_ListSeriesAlphabeticallyWithTodosFirst_When_EnteringSeries()
    {
        SeriesListViewModel viewModel = CreateViewModel();

        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        // Las series, ordenadas alfabéticamente; la película queda fuera.
        viewModel.FilteredSeriesGroups.Select(series => series.Title)
            .Should().ContainInOrder("Alfa", "Beta", "Zeta");
        viewModel.SeriesGroupNames.Should().ContainInOrder("Todos", "Comedia", "Series");
        viewModel.SelectedSeriesGroupName.Should().Be("Todos");
        viewModel.HasNoSeriesGroups.Should().BeFalse();
    }

    [Fact]
    public async Task Should_FilterByGroup_When_GroupIsSelected()
    {
        SeriesListViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.SelectedSeriesGroupName = "Series";
        await viewModel.WhenSeriesFilterAppliedAsync();

        viewModel.FilteredSeriesGroups.Select(series => series.Title)
            .Should().ContainInOrder("Beta", "Zeta");

        viewModel.SelectedSeriesGroupName = "Comedia";
        await viewModel.WhenSeriesFilterAppliedAsync();

        viewModel.FilteredSeriesGroups.Select(series => series.Title)
            .Should().ContainSingle(title => title == "Alfa");
    }

    [Fact]
    public async Task Should_FilterByTitleWithinAllSeries_When_Searching()
    {
        SeriesListViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.SearchText = "ta";
        await viewModel.WhenSeriesFilterAppliedAsync();

        // "ta" casa con Beta y Zeta, no con Alfa.
        viewModel.FilteredSeriesGroups.Select(series => series.Title)
            .Should().ContainInOrder("Beta", "Zeta");
    }

    [Fact]
    public async Task Should_FilterByTitleWithinSelectedGroup_When_Searching()
    {
        SeriesListViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.SelectedSeriesGroupName = "Series";
        viewModel.SearchText = "alfa";
        await viewModel.WhenSeriesFilterAppliedAsync();

        // "Alfa" es del grupo "Comedia": dentro de "Series" no hay nada.
        viewModel.FilteredSeriesGroups.Should().BeEmpty();
        viewModel.HasNoSeriesGroups.Should().BeTrue();

        viewModel.SearchText = "beta";
        await viewModel.WhenSeriesFilterAppliedAsync();

        viewModel.FilteredSeriesGroups.Select(series => series.Title)
            .Should().ContainSingle(title => title == "Beta");
    }

    [Fact]
    public async Task Should_ShowSpinner_When_EnteringSeries()
    {
        SeriesListViewModel viewModel = CreateViewModel();
        // Se registran las transiciones del spinner: afirmar IsBusy
        // justo tras lanzar EnterAsync es una carrera contra su
        // continuación en otro hilo (puede terminar antes de mirar).
        var busyStates = new List<bool>();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.IsBusy))
            {
                busyStates.Add(viewModel.IsBusy);
            }
        };

        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        busyStates.Should().Contain(true);
        viewModel.IsBusy.Should().BeFalse();
        viewModel.FilteredSeriesGroups.Should().HaveCount(3);
    }

    [Fact]
    public async Task Should_ResetSelection_When_SeriesIsSelected()
    {
        SeriesListViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        // La selección se reenvía al ChannelsViewModel (que navega al
        // detalle) y se resetea, como SelectedSeriesGroup allí. Sin
        // Shell en los tests la navegación falla y queda registrada,
        // pero la selección ya está reseteada.
        viewModel.SelectedSeriesGroup = viewModel.FilteredSeriesGroups[0];

        viewModel.SelectedSeriesGroup.Should().BeNull();
    }

    [Fact]
    public void Should_DeriveGroupNamesFromEpisodes_When_SeriesSpansGroups()
    {
        var series = new SeriesGroup(
            "mixta",
            "Mixta",
            null,
            [
                new SeriesSeason(1, "Temporada 1", [BuildEpisode("Mixta S01E01", "Comedia")]),
                new SeriesSeason(2, "Temporada 2", [BuildEpisode("Mixta S02E01", "Series")]),
            ]);

        SeriesListViewModel.GroupNamesOf(series).Should().ContainInOrder("Comedia", "Series");
    }

    private static Channel BuildEpisode(string title, string group) =>
        new(1, title, new Uri("https://example.test/episodio.m3u8"), null, group, DomainContentKind.Episode, null, null);
}
