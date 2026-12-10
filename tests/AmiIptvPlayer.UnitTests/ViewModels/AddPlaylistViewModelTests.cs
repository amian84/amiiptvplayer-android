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

public sealed class AddPlaylistViewModelTests
{
    private static readonly Uri FirstUri = new("https://example.com/first.m3u");
    private static readonly Uri SecondUri = new("https://example.com/second.m3u");
    private static readonly Uri FirstChannelUri = new("https://example.test/first-one.m3u8");
    private static readonly Uri SecondChannelUri = new("https://example.test/second-one.m3u8");

    private static readonly ParsedPlaylist FirstParsed = new(
        [new ParsedPlaylistEntry(1, "First One", FirstChannelUri, null, "News", DomainContentKind.Live, null, null)],
        ["News"],
        null);

    private static readonly ParsedPlaylist SecondParsed = new(
        [new ParsedPlaylistEntry(1, "Second One", SecondChannelUri, null, "Sports", DomainContentKind.Live, null, null)],
        ["Sports"],
        null);

    private static readonly SavedPlaylist First = new("first-id", "First", FirstUri, "Agent", 30, true, null);
    private static readonly SavedPlaylist Second = new("second-id", "Second", SecondUri, "Agent", 30, true, null);

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IEpgService _epgService = Substitute.For<IEpgService>();
    private readonly IEpgMatchStore _epgMatchStore = Substitute.For<IEpgMatchStore>();
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
    private readonly IChannelVariantPicker _variantPicker = Substitute.For<IChannelVariantPicker>();
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly AddPlaylistViewModel _viewModel;

    public AddPlaylistViewModelTests()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Uri>() == SecondUri ? SecondParsed : FirstParsed);
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([First, Second]);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(First);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        var playbackCoordinator = new PlaybackCoordinator();
        var player = new PlayerViewModel(playbackCoordinator, NullLogger<PlayerViewModel>.Instance);
        _channelsViewModel = new ChannelsViewModel(new ChannelsViewModelDependencies(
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
        _viewModel = new AddPlaylistViewModel(service, _playlistStore, _channelsViewModel, NullLogger<AddPlaylistViewModel>.Instance);
    }

    [Fact]
    public async Task Should_MarkActivePlaylist_When_SavedPlaylistsAreLoaded()
    {
        await _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null);

        _viewModel.SavedPlaylists.Should().HaveCount(2);
        _viewModel.SavedPlaylists[0].IsActive.Should().BeTrue();
        _viewModel.SavedPlaylists[0].IsNotActive.Should().BeFalse();
        _viewModel.SavedPlaylists[1].IsActive.Should().BeFalse();
        _viewModel.SavedPlaylists[1].IsNotActive.Should().BeTrue();
    }

    [Fact]
    public async Task Should_MarkSecondPlaylistAsActive_When_SecondPlaylistIsActive()
    {
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Second);

        await _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null);

        _viewModel.SavedPlaylists[0].IsActive.Should().BeFalse();
        _viewModel.SavedPlaylists[1].IsActive.Should().BeTrue();
        _viewModel.SavedPlaylists[1].IsNotActive.Should().BeFalse();
    }

    [Fact]
    public async Task Should_ReloadChannelsAndChangeActiveMark_When_AnotherPlaylistIsActivated()
    {
        await _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null);
        await _channelsViewModel.InitializeAsync(TestContext.Current.CancellationToken);
        _channelsViewModel.VisibleChannels.Should().ContainSingle().Which.Title.Should().Be("First One");
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Second);

        await _viewModel.SetActiveCommand.ExecuteAsync(Second);

        await _playlistStore.Received(1).SetActiveAsync("second-id", Arg.Any<CancellationToken>());
        _viewModel.SavedPlaylists[0].IsActive.Should().BeFalse();
        _viewModel.SavedPlaylists[1].IsActive.Should().BeTrue();
        _channelsViewModel.VisibleChannels.Should().ContainSingle().Which.Title.Should().Be("Second One");
        _viewModel.StatusMessage.Should().Be("Lista activa: Second.");
    }

    [Fact]
    public async Task Should_ShowSpinner_When_SavedPlaylistsAreLoaded()
    {
        // La carga se retiene en la primera lectura para que la
        // comprobación del spinner no dependa de quién gane la carrera
        // entre el hilo del test y la continuación tras Task.Yield().
        var loadTcs = new TaskCompletionSource<IReadOnlyList<SavedPlaylist>>();
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns(loadTcs.Task);

        Task loading = _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null);

        // Cargar las listas deja la UI no responsiva: el spinner está
        // activo durante la carga y se baja al terminar.
        _viewModel.IsBusy.Should().BeTrue();
        loadTcs.SetResult([First, Second]);
        await loading;
        _viewModel.IsBusy.Should().BeFalse();
        _viewModel.SavedPlaylists.Should().HaveCount(2);
    }

    [Fact]
    public async Task Should_ShowSpinner_When_AnotherPlaylistIsActivated()
    {
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Second);
        // La activación se retiene hasta que el test la libera, para
        // que la comprobación del spinner no dependa de una carrera.
        var activateTcs = new TaskCompletionSource();
        _playlistStore.SetActiveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(activateTcs.Task);

        Task activating = _viewModel.SetActiveCommand.ExecuteAsync(Second);

        // Activar otra lista la recarga: el spinner está activo durante
        // el refresco y se baja al terminar.
        _viewModel.IsBusy.Should().BeTrue();
        activateTcs.SetResult();
        await activating;
        _viewModel.IsBusy.Should().BeFalse();
    }
}
