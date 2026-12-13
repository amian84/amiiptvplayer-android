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

public sealed class SeriesListViewModelTests
{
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

    private SeriesListViewModel CreateViewModel(PlaylistCatalog? catalog = null)
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(catalog ?? TestCatalog.Catalog(TestCatalog.Entry(1, "Alfa S01E01", new Uri("https://example.test/alfa-s1e1.m3u8"), null, "Comedia", AmiIptvParser.ContentKind.Episode, null, null),
                TestCatalog.Entry(2, "Alfa S01E02", new Uri("https://example.test/alfa-s1e2.m3u8"), null, "Comedia", AmiIptvParser.ContentKind.Episode, null, null),
                TestCatalog.Entry(3, "Beta S01E01", new Uri("https://example.test/beta-s1e1.m3u8"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
                TestCatalog.Entry(4, "Zeta S01E01", new Uri("https://example.test/zeta-s1e1.m3u8"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
                TestCatalog.Entry(5, "Zeta S02E01", new Uri("https://example.test/zeta-s2e1.m3u8"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
                TestCatalog.Entry(6, "Zorro", new Uri("https://example.test/zorro.mp4"), null, "Cine", AmiIptvParser.ContentKind.Movie, null, null)));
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

    // Pauta 70: solo se crea la primera ventana de series (20+20) y
    // al hacer scroll se piden las siguientes al catálogo.
    [Fact]
    public async Task Should_CreateOnlyFirstWindow_When_ThereAreManySeries()
    {
        var entries = new List<PlaylistEntry>(85);
        for (int i = 1; i <= 85; i++)
        {
            entries.Add(TestCatalog.Entry(
                i,
                $"Serie {i:00} S01E01",
                new Uri($"https://example.test/serie-{i:00}-s1e1.m3u8"),
                null,
                "Series",
                AmiIptvParser.ContentKind.Episode,
                null,
                null));
        }

        SeriesListViewModel viewModel = CreateViewModel(TestCatalog.Catalog(entries.ToArray()));

        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.FilteredSeriesGroups.Should().HaveCount(ChannelsViewModel.WindowSize);
        viewModel.FilteredSeriesGroups[0].Title.Should().Be("Serie 01");

        await viewModel.LoadMoreSeriesCommand.ExecuteAsync(null);

        viewModel.FilteredSeriesGroups.Should().HaveCount(80);

        await viewModel.LoadMoreSeriesCommand.ExecuteAsync(null);

        viewModel.FilteredSeriesGroups.Should().HaveCount(85);
    }

    [Fact]
    public async Task Should_ClearErrorMessage_When_RefilterSucceeds()
    {
        SeriesListViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);
        viewModel.ErrorMessage = "Error anterior que ya no vale.";

        await viewModel.ApplyFilterAsync(TestContext.Current.CancellationToken);

        viewModel.ErrorMessage.Should().BeNull();
        viewModel.FilteredSeriesGroups.Should().NotBeEmpty();
    }
}
