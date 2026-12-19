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

// Pauta 41: ficha de detalle para los episodios de las series, igual
// que la de películas (pauta 28).
public sealed class EpisodeDetailViewModelTests
{
    private static readonly Uri EpisodeUri = new("https://example.test/sausage-s1e1.m3u8");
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
    private readonly PlaybackCoordinator _playbackCoordinator = new();
    private PlayerViewModel? _player;

    private EpisodeDetailViewModel CreateViewModel(string? tmdbApiKey = null)
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(TestCatalog.Catalog(TestCatalog.Entry(1, "Sausage Party: Foodtopia (2024) S01E01", EpisodeUri, "https://example.test/sausage.png", "Series", AmiIptvParser.ContentKind.Episode, null, null),
                TestCatalog.Entry(2, "News One", new Uri("https://example.test/news.m3u8"), null, "News", AmiIptvParser.ContentKind.Live, null, null)));
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetTmdbApiKeyAsync(Arg.Any<CancellationToken>()).Returns(tmdbApiKey);
        var player = new PlayerViewModel(_playbackCoordinator, NullLogger<PlayerViewModel>.Instance);
        _player = player;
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
            _playbackCoordinator,
            NullLogService.Instance));
        return new EpisodeDetailViewModel(
            channels,
            _appSettingsStore,
            player,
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
        viewModel.ErrorMessage.Should().Be("No se encontró el episodio.");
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
    public async Task Should_StopPlaybackAndShowError_When_PlayerNavigationFails()
    {
        EpisodeDetailViewModel viewModel = CreateViewModel();
        await viewModel.LoadEpisodeAsync(EpisodeUri.ToString(), TestContext.Current.CancellationToken);

        // La navegación a PlayerPage falla en tests (sin Shell): la
        // reproducción se para, el coordinador queda limpio y la
        // ficha enseña su error (OQ-3).
        await viewModel.PlayEpisodeCommand.ExecuteAsync(null);

        viewModel.ErrorMessage.Should().Be("No se pudo reproducir el episodio.");
        _playbackCoordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        _playbackCoordinator.IsPlaying.Should().BeFalse();
        _player!.CurrentSource.Should().BeNull();
    }

    [Fact]
    public async Task Should_ShowError_When_KeyBelongsToLiveChannel()
    {
        EpisodeDetailViewModel viewModel = CreateViewModel();

        await viewModel.LoadEpisodeAsync("https://example.test/news.m3u8", TestContext.Current.CancellationToken);

        viewModel.HasEpisode.Should().BeFalse();
        viewModel.ErrorMessage.Should().Be("Ese contenido no es un episodio.");
    }

    [Fact]
    public void Should_BuildEpisodeDetailRoute_When_EpisodeIsGiven() =>
        EpisodeDetailViewModel.EpisodeDetailRoute(EpisodeUri.ToString())
            .Should().Be("EpisodeDetailPage?episode=https%3A%2F%2Fexample.test%2Fsausage-s1e1.m3u8");
}
