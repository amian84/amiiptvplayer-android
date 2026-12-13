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

// El toque en un episodio del detalle de la serie abre su ficha, no
// el popup de EPG: los episodios resueltos por SeriesDetailViewModel
// llevan ShowEpisodeDetailCommand como comando de ficha.
public sealed class SeriesDetailEpisodeNavigationTests
{
    private static readonly Uri EpisodeOneUri = new("https://example.test/s1e1.m3u8");
    private static readonly Uri EpisodeTwoUri = new("https://example.test/s1e2.m3u8");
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

    private async Task<ChannelsViewModel> CreateChannelsViewModelAsync()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(TestCatalog.Catalog(TestCatalog.Entry(1, "Sausage Party: Foodtopia (2024) S01E01", EpisodeOneUri, "https://example.test/sausage.png", "Series", AmiIptvParser.ContentKind.Episode, null, null),
                TestCatalog.Entry(2, "Sausage Party: Foodtopia (2024) S01E02", EpisodeTwoUri, "https://example.test/sausage.png", "Series", AmiIptvParser.ContentKind.Episode, null, null)));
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
    public async Task Should_OpenEpisodeDetail_When_EpisodeIsTappedInSeriesDetail()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);

        detail.LoadSeries(channels.QuerySeriesWindow(null, null, 0, 40).Items[0].Key);
        await detail.LoadSeasonEpisodesAsync(detail.Seasons[0]);

        ChannelItemViewModel episode = detail.Seasons[0].Episodes[0];
        episode.ShowInfoCommand.Should().BeSameAs(detail.ShowEpisodeDetailCommand);
        SeriesDetailViewModel.EpisodeDetailRoute(episode)
            .Should().Be("EpisodeDetailPage?episode=https%3A%2F%2Fexample.test%2Fs1e1.m3u8");
    }
}
