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

// Pauta 41: ficha de detalle para los episodios de las series, igual
// que la de películas (pauta 28).
public sealed class EpisodeDetailViewModelTests
{
    private static readonly Uri EpisodeUri = new("https://example.test/sausage-s1e1.m3u8");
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

    private EpisodeDetailViewModel CreateViewModel(string? tmdbApiKey = null)
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ParsedPlaylist(
            [
                new ParsedPlaylistEntry(1, "Sausage Party: Foodtopia (2024) S01E01", EpisodeUri, "https://example.test/sausage.png", "Series", DomainContentKind.Episode, null, null),
                new ParsedPlaylistEntry(2, "News One", new Uri("https://example.test/news.m3u8"), null, "News", DomainContentKind.Live, null, null),
            ],
            ["Series", "News"],
            null));
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetTmdbApiKeyAsync(Arg.Any<CancellationToken>()).Returns(tmdbApiKey);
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
        return new EpisodeDetailViewModel(
            channels,
            _appSettingsStore,
            player,
            _variantPicker,
            NullLogger<EpisodeDetailViewModel>.Instance);
    }

    [Fact]
    public async Task Should_ShowM3uTitleAndTmdbHint_When_NoTmdbApiKeyIsConfigured()
    {
        EpisodeDetailViewModel viewModel = CreateViewModel();

        await viewModel.LoadEpisodeAsync(EpisodeUri.ToString(), TestContext.Current.CancellationToken);

        viewModel.HasEpisode.Should().BeTrue();
        viewModel.Title.Should().Be("Sausage Party: Foodtopia (2024) S01E01");
        viewModel.SeriesTitle.Should().Be("Sausage Party: Foodtopia");
        viewModel.LogoUrl.Should().Be("https://example.test/sausage.png");
        viewModel.Description.Should().Be(EpisodeDetailViewModel.NoTmdbDescription);
        viewModel.ActorsText.Should().Be(EpisodeDetailViewModel.NoTmdbActors);
        viewModel.RatingText.Should().Be(EpisodeDetailViewModel.NoRating);
        viewModel.TmdbApiKeyConfigured.Should().BeFalse();
    }

    [Fact]
    public async Task Should_MarkTmdbAsConfigured_When_ApiKeyExists()
    {
        EpisodeDetailViewModel viewModel = CreateViewModel("tmdb-key");

        await viewModel.LoadEpisodeAsync(EpisodeUri.ToString(), TestContext.Current.CancellationToken);

        // La llamada a TMDB todavía no está implementada: con clave, los
        // campos quedan vacíos para que el matching los rellene.
        viewModel.TmdbApiKeyConfigured.Should().BeTrue();
        viewModel.Title.Should().Be("Sausage Party: Foodtopia (2024) S01E01");
        viewModel.Description.Should().BeEmpty();
        viewModel.ActorsText.Should().BeEmpty();
        viewModel.RatingText.Should().Be(EpisodeDetailViewModel.NoRating);
    }

    [Fact]
    public async Task Should_ShowNoEpisode_When_EpisodeKeyIsUnknown()
    {
        EpisodeDetailViewModel viewModel = CreateViewModel();

        await viewModel.LoadEpisodeAsync("https://example.test/no-existe.m3u8", TestContext.Current.CancellationToken);

        viewModel.HasEpisode.Should().BeFalse();
        viewModel.HasNoEpisode.Should().BeTrue();
        viewModel.Title.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_ShowNoEpisode_When_EpisodeKeyIsEmpty()
    {
        EpisodeDetailViewModel viewModel = CreateViewModel();

        await viewModel.LoadEpisodeAsync(null, TestContext.Current.CancellationToken);

        viewModel.HasEpisode.Should().BeFalse();
        viewModel.HasNoEpisode.Should().BeTrue();
    }

    [Fact]
    public async Task Should_ShowSpinner_When_LoadingEpisodeAsync()
    {
        EpisodeDetailViewModel viewModel = CreateViewModel();

        var busyStates = new List<bool>();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.IsBusy))
            {
                busyStates.Add(viewModel.IsBusy);
            }
        };

        await viewModel.LoadEpisodeAsync(EpisodeUri.ToString(), TestContext.Current.CancellationToken);

        busyStates.Should().Contain(true);
        viewModel.IsBusy.Should().BeFalse();
        viewModel.Title.Should().Be("Sausage Party: Foodtopia (2024) S01E01");
    }

    [Fact]
    public async Task Should_DoNothing_When_PlayingWithoutEpisode()
    {
        EpisodeDetailViewModel viewModel = CreateViewModel();

        await viewModel.PlayEpisodeCommand.ExecuteAsync(null);

        viewModel.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void Should_BuildEpisodeDetailRoute_When_EpisodeIsGiven() =>
        EpisodeDetailViewModel.EpisodeDetailRoute(EpisodeUri.ToString())
            .Should().Be("EpisodeDetailPage?episode=https%3A%2F%2Fexample.test%2Fsausage-s1e1.m3u8");
}

// El toque en un episodio del detalle de la serie abre su ficha, no
// el popup de EPG: los episodios resueltos por SeriesDetailViewModel
// llevan ShowEpisodeDetailCommand como comando de ficha.
public sealed class SeriesDetailEpisodeNavigationTests
{
    private static readonly Uri EpisodeOneUri = new("https://example.test/s1e1.m3u8");
    private static readonly Uri EpisodeTwoUri = new("https://example.test/s1e2.m3u8");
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

    private async Task<ChannelsViewModel> CreateChannelsViewModelAsync()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ParsedPlaylist(
            [
                new ParsedPlaylistEntry(1, "Sausage Party: Foodtopia (2024) S01E01", EpisodeOneUri, "https://example.test/sausage.png", "Series", DomainContentKind.Episode, null, null),
                new ParsedPlaylistEntry(2, "Sausage Party: Foodtopia (2024) S01E02", EpisodeTwoUri, "https://example.test/sausage.png", "Series", DomainContentKind.Episode, null, null),
            ],
            ["Series"],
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
        await channels.InitializeAsync(TestContext.Current.CancellationToken);
        return channels;
    }

    [Fact]
    public async Task Should_OpenEpisodeDetail_When_EpisodeIsTappedInSeriesDetail()
    {
        ChannelsViewModel channels = await CreateChannelsViewModelAsync();
        var detail = new SeriesDetailViewModel(channels, NullLogger<SeriesDetailViewModel>.Instance);

        detail.LoadSeries(channels.SeriesGroups[0].Key);

        ChannelItemViewModel episode = detail.Seasons[0].Episodes[0];
        episode.ShowInfoCommand.Should().BeSameAs(detail.ShowEpisodeDetailCommand);
        SeriesDetailViewModel.EpisodeDetailRoute(episode)
            .Should().Be("EpisodeDetailPage?episode=https%3A%2F%2Fexample.test%2Fs1e1.m3u8");
    }
}
