using System.Windows.Input;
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

// Pauta 13 (reproductor único) y pauta 14 (ciclo de vida) a nivel de
// ViewModel/servicio: nunca suenan dos canales a la vez, al salir de
// una vista el reproductor se para y al volver se reanuda el mismo canal.
public sealed class PlayerPlaybackTests
{
    private static readonly Uri NewsUri = new("https://example.test/news-one.m3u8");
    private static readonly Uri SportUri = new("https://example.test/sport-one.m3u8");
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    // Catálogo nuevo por test: PlaylistCatalog cachea claves de
    // agrupación con TTL, así que compartir una instancia estática
    // entre tests paralelos es estado mutable compartido.
    private static PlaylistCatalog SampleCatalog() => TestCatalog.Catalog(
        TestCatalog.Entry(1, "News One", NewsUri, null, "News", AmiIptvParser.ContentKind.Live, null, null),
        TestCatalog.Entry(2, "Sport One", SportUri, null, "Sports", AmiIptvParser.ContentKind.Live, null, null));

    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, null);

    private static (ChannelsViewModel ViewModel, PlayerViewModel Player, PlaybackCoordinator Coordinator) CreatePlayback(
        PlaylistCatalog? catalog = null,
        IAppSettingsStore? settingsStore = null,
        IHistoryStore? history = null)
    {
        IPlaylistStore playlistStore = Substitute.For<IPlaylistStore>();
        IFavouriteStore favouriteStore = Substitute.For<IFavouriteStore>();
        IHistoryStore historyStore = history ?? Substitute.For<IHistoryStore>();
        IAppSettingsStore appSettingsStore = settingsStore ?? Substitute.For<IAppSettingsStore>();
        IEpgService epgService = Substitute.For<IEpgService>();
        IEpgMatchStore epgMatchStore = Substitute.For<IEpgMatchStore>();
        IEpgDiagnosticsStore epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
        IChannelVariantPicker variantPicker = Substitute.For<IChannelVariantPicker>();
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(catalog ?? SampleCatalog());
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);

        // Reloj fijo: la frescura de caché/EPG y el temporizador de
        // borrado del error no deben depender de la hora real.
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 18, 0, 0, TimeSpan.Zero));
        var coordinator = new PlaybackCoordinator();
        var player = new PlayerViewModel(coordinator, NullLogger<PlayerViewModel>.Instance, timeProvider);
        var viewModel = new ChannelsViewModel(new ChannelsViewModelDependencies(
            service,
            playlistStore,
            favouriteStore,
            historyStore,
            player,
            appSettingsStore,
            NullLogger<ChannelsViewModel>.Instance,
            epgService,
            epgMatchStore,
            timeProvider,
            epgDiagnosticsStore,
            variantPicker,
            coordinator,
            NullLogService.Instance));
        return (viewModel, player, coordinator);
    }

    private static async Task<(ChannelsViewModel ViewModel, PlayerViewModel Player, PlaybackCoordinator Coordinator)> CreateLoadedPlaybackAsync(
        CancellationToken cancellationToken)
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) = CreatePlayback();
        await viewModel.InitializeAsync(cancellationToken);
        return (viewModel, player, coordinator);
    }

    [Fact]
    public async Task Should_StopInline_When_FullscreenPlaybackStarts()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel inline = viewModel.VisibleChannels[0];
        ChannelItemViewModel fullscreen = viewModel.VisibleChannels[1];
        viewModel.PlayInlineCommand.Execute(inline);

        await player.PlayChannelAsync(fullscreen, TestContext.Current.CancellationToken);

        viewModel.InlineSource.Should().BeNull();
        viewModel.InlineChannel.Should().BeNull();
        player.CurrentSource.Should().Be(SportUri.AbsoluteUri);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Fullscreen);
    }

    [Fact]
    public async Task Should_StopFullscreen_When_InlinePlaybackStarts()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel fullscreen = viewModel.VisibleChannels[0];
        ChannelItemViewModel inline = viewModel.VisibleChannels[1];
        await player.PlayChannelAsync(fullscreen, TestContext.Current.CancellationToken);

        viewModel.PlayInlineCommand.Execute(inline);

        player.CurrentSource.Should().BeNull();
        viewModel.InlineSource.Should().Be(SportUri.AbsoluteUri);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
    }

    [Fact]
    public async Task Should_SwitchToSecondChannel_When_AnotherChannelPlaysFullscreen()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, _) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel first = viewModel.VisibleChannels[0];
        ChannelItemViewModel second = viewModel.VisibleChannels[1];
        await player.PlayChannelAsync(first, TestContext.Current.CancellationToken);

        await player.PlayChannelAsync(second, TestContext.Current.CancellationToken);

        player.CurrentChannel.Should().Be(second);
        player.CurrentSource.Should().Be(SportUri.AbsoluteUri);
    }

    [Fact]
    public async Task Should_SwitchToSecondChannel_When_AnotherChannelPlaysInline()
    {
        (ChannelsViewModel viewModel, _, _) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel first = viewModel.VisibleChannels[0];
        ChannelItemViewModel second = viewModel.VisibleChannels[1];
        viewModel.PlayInlineCommand.Execute(first);

        viewModel.PlayInlineCommand.Execute(second);

        viewModel.InlineChannel.Should().Be(second);
        viewModel.InlineSource.Should().Be(SportUri.AbsoluteUri);
    }

    [Fact]
    public async Task Should_StopInlineAndFullscreen_When_PlayerNavigationFails()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        viewModel.PlayInlineCommand.Execute(channel);

        // La navegación a PlayerPage falla en tests (sin Shell): ni el
        // reproductor en línea ni el de pantalla completa quedan
        // sonando y el coordinador queda limpio (OQ-3), sin volver a
        // sonar en línea.
        await viewModel.PlayInlineFullscreenCommand.ExecuteAsync(null);

        viewModel.ErrorMessage.Should().Be(PlayerViewModel.PlaybackErrorMessage);
        viewModel.InlineSource.Should().BeNull();
        viewModel.InlineIsPlaying.Should().BeFalse();
        player.CurrentSource.Should().BeNull();
        player.FullscreenIsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        coordinator.IsPlaying.Should().BeFalse();
    }

    [Fact]
    public async Task Should_KeepPlayingFullscreen_When_PlayerNavigationSucceeds()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];

        await player.PlayChannelAndNavigateAsync(
            channel,
            _ => Task.CompletedTask,
            TestContext.Current.CancellationToken);

        player.CurrentChannel.Should().Be(channel);
        player.CurrentSource.Should().Be(NewsUri.AbsoluteUri);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Fullscreen);
        coordinator.IsPlaying.Should().BeTrue();
    }

    [Fact]
    public async Task Should_StopPlaybackAndRethrow_When_PlayerNavigationThrows()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        var navigationFailure = new InvalidOperationException("No Shell.");

        Func<Task> playAndNavigate = () => player.PlayChannelAndNavigateAsync(
            channel,
            _ => Task.FromException(navigationFailure),
            TestContext.Current.CancellationToken);

        await playAndNavigate.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("No Shell.");
        player.CurrentChannel.Should().Be(channel);
        player.CurrentSource.Should().BeNull();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        coordinator.IsPlaying.Should().BeFalse();
    }

    [Fact]
    public async Task Should_KeepOtherChannelPlaying_When_NavigationFailsAfterInlineSwitch()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        ChannelItemViewModel other = viewModel.VisibleChannels[1];

        // Mientras se navega a pantalla completa el usuario pone otro
        // canal en línea: si la navegación falla, ese canal válido
        // no se para por el fallo ajeno.
        Func<Task> playAndNavigate = () => player.PlayChannelAndNavigateAsync(
            channel,
            _ =>
            {
                viewModel.PlayInlineCommand.Execute(other);
                return Task.FromException(new InvalidOperationException("No Shell."));
            },
            TestContext.Current.CancellationToken);

        await playAndNavigate.Should().ThrowAsync<InvalidOperationException>();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.IsPlaying.Should().BeTrue();
        coordinator.CurrentChannel.Should().Be(other);
        viewModel.InlineSource.Should().Be(SportUri.AbsoluteUri);
    }

    [Fact]
    public async Task Should_IgnoreSecondNavigation_When_FirstIsStillNavigating()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        ChannelItemViewModel other = viewModel.VisibleChannels[1];
        var navigationGate = new TaskCompletionSource();
        bool secondNavigated = false;

        Task first = player.PlayChannelAndNavigateAsync(
            channel,
            _ => navigationGate.Task,
            TestContext.Current.CancellationToken);
        await player.PlayChannelAndNavigateAsync(
            other,
            _ =>
            {
                secondNavigated = true;
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);
        navigationGate.SetResult();
        await first;

        secondNavigated.Should().BeFalse();
        coordinator.CurrentChannel.Should().Be(channel);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Fullscreen);
        coordinator.IsPlaying.Should().BeTrue();
    }

    [Fact]
    public async Task Should_StopPlayback_When_PlayerNavigationIsCancelled()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        using var cancellation = new CancellationTokenSource();

        Func<Task> playAndNavigate = () => player.PlayChannelAndNavigateAsync(
            channel,
            token =>
            {
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            },
            cancellation.Token);

        await playAndNavigate.Should().ThrowAsync<OperationCanceledException>();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        coordinator.IsPlaying.Should().BeFalse();
        player.CurrentSource.Should().BeNull();
        player.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task Should_KeepInlineSource_When_PauseInlineIsCalled()
    {
        (ChannelsViewModel viewModel, _, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        viewModel.PlayInlineCommand.Execute(channel);

        viewModel.PauseInline();

        coordinator.IsPlaying.Should().BeFalse();
        coordinator.CurrentChannel.Should().Be(channel);
        viewModel.InlineChannel.Should().Be(channel);
        viewModel.InlineSource.Should().Be(NewsUri.AbsoluteUri);
    }

    [Fact]
    public async Task Should_KeepSameChannelPaused_When_ReturningHomeAfterPause()
    {
        (ChannelsViewModel viewModel, _, _) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        viewModel.PlayInlineCommand.Execute(channel);
        viewModel.PauseInline();

        // Pauta 51: volver a Inicio no autorreproduce; se queda
        // en pausa por donde iba.
        bool resumed = viewModel.ResumeInline();

        resumed.Should().BeFalse();
        viewModel.InlineIsPlaying.Should().BeFalse();
        viewModel.InlineChannel.Should().Be(channel);
        viewModel.InlineSource.Should().Be(NewsUri.AbsoluteUri);
    }

    // Volver a Inicio saliendo de pantalla completa no es volver
    // navegando desde otra sección: si sonaba, sigue sonando en
    // línea aunque el ajuste de autorreproducir esté desactivado
    // (prueba en el móvil de la PR #7). La marca de traspaso se
    // consume una vez: la siguiente vuelta navegando sí pausa.
    [Fact]
    public async Task Should_KeepPlaying_When_ReturningHomeFromFullscreen()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        await player.PlayChannelAsync(channel, TestContext.Current.CancellationToken);

        player.ExitToInline();
        bool resumed = viewModel.ResumeInline();

        resumed.Should().BeTrue();
        coordinator.IsPlaying.Should().BeTrue();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        viewModel.InlineIsPlaying.Should().BeTrue();
        viewModel.InlineChannel.Should().Be(channel);

        viewModel.PauseInline();
        bool resumedAgain = viewModel.ResumeInline();

        resumedAgain.Should().BeFalse();
        viewModel.InlineIsPlaying.Should().BeFalse();
    }

    // En pausa en pantalla completa, al volver a Inicio sigue en
    // pausa por donde iba, sin autorreproducir.
    [Fact]
    public async Task Should_StayPaused_When_ReturningHomeFromFullscreenPaused()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        await player.PlayChannelAsync(channel, TestContext.Current.CancellationToken);
        coordinator.Pause(PlaybackTarget.Fullscreen);

        player.ExitToInline();
        bool resumed = viewModel.ResumeInline();

        resumed.Should().BeFalse();
        coordinator.IsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        viewModel.InlineIsPlaying.Should().BeFalse();
        viewModel.InlineChannel.Should().Be(channel);
        viewModel.InlineSource.Should().Be(NewsUri.AbsoluteUri);
    }

    [Fact]
    public void Should_NotResume_When_ResumeInlineIsCalledWithoutChannel()
    {
        (ChannelsViewModel viewModel, _, _) = CreatePlayback();

        bool resumed = viewModel.ResumeInline();

        resumed.Should().BeFalse();
        viewModel.InlineSource.Should().BeNull();
    }

    [Fact]
    public async Task Should_ResumeSameChannel_When_ResumeFullscreenIsCalledAfterPause()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        await player.PlayChannelAsync(channel, TestContext.Current.CancellationToken);
        coordinator.Pause(PlaybackTarget.Fullscreen);

        bool resumed = player.ResumeFullscreen();

        resumed.Should().BeTrue();
        player.CurrentChannel.Should().Be(channel);
        player.CurrentSource.Should().Be(NewsUri.AbsoluteUri);
    }

    [Fact]
    public void Should_NotResumeFullscreen_When_ResumeFullscreenIsCalledWithoutChannel()
    {
        var coordinator = new PlaybackCoordinator();
        var player = new PlayerViewModel(coordinator, NullLogger<PlayerViewModel>.Instance);

        bool resumed = player.ResumeFullscreen();

        resumed.Should().BeFalse();
        player.CurrentSource.Should().BeNull();
    }

    [Fact]
    public async Task Should_StopBothPlayers_When_StopAllIsCalled()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel inline = viewModel.VisibleChannels[0];
        ChannelItemViewModel fullscreen = viewModel.VisibleChannels[1];
        viewModel.PlayInlineCommand.Execute(inline);

        coordinator.StopAll();

        coordinator.IsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        viewModel.InlineSource.Should().BeNull();
        await player.PlayChannelAsync(fullscreen, TestContext.Current.CancellationToken);

        coordinator.StopAll();

        coordinator.IsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        player.CurrentSource.Should().BeNull();
    }

    [Fact]
    public async Task Should_KeepSameChannelPaused_When_ReturningHomeAfterStopAll()
    {
        (ChannelsViewModel viewModel, _, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        viewModel.PlayInlineCommand.Execute(channel);
        coordinator.StopAll();

        bool resumed = viewModel.ResumeInline();

        resumed.Should().BeFalse();
        viewModel.InlineIsPlaying.Should().BeFalse();
        viewModel.InlineChannel.Should().Be(channel);
        viewModel.InlineSource.Should().Be(NewsUri.AbsoluteUri);
    }

    // Pauta 23 (singleton a nivel de ViewModel): reproducir en Canales
    // (pantalla completa) y luego el mismo canal en Inicio (en línea)
    // deja una sola reproducción: la fuente de pantalla completa se
    // vacía, solo queda la fuente en línea y un solo objetivo activo.
    [Fact]
    public async Task Should_KeepSingleInlinePlayback_When_FullscreenChannelPlaysInlineAfterwards()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        await player.PlayChannelAsync(channel, TestContext.Current.CancellationToken);

        viewModel.PlayInlineCommand.Execute(channel);

        raised.Should().Be(2);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
        coordinator.IsPlaying.Should().BeTrue();
        player.CurrentSource.Should().BeNull();
        viewModel.InlineSource.Should().Be(NewsUri.AbsoluteUri);
    }

    // Pauta 23: doble toque en el mismo canal de Inicio no duplica la
    // reproducción: el coordinador no emite un segundo cambio y la
    // fuente en línea sigue siendo una sola.
    [Fact]
    public async Task Should_NotDuplicatePlayback_When_PlayInlineIsCalledTwiceForSameChannel()
    {
        (ChannelsViewModel viewModel, _, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        viewModel.PlayInlineCommand.Execute(channel);

        viewModel.PlayInlineCommand.Execute(channel);

        raised.Should().Be(1);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
        viewModel.InlineSource.Should().Be(NewsUri.AbsoluteUri);
    }

    // Pauta 23: salir de Inicio (pausa) y volver (reanudar) no duplica
    // la reproducción: un cambio por cada paso (Play, Pause, Resume) y
    // una sola fuente en línea, sin fuente a pantalla completa.
    [Fact]
    public async Task Should_NotDuplicatePlayback_When_ReturningHomeAfterPause()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        viewModel.PlayInlineCommand.Execute(channel);
        viewModel.PauseInline();

        bool resumed = viewModel.ResumeInline();

        // Pauta 51: en pausa al volver, sin evento nuevo ni
        // duplicar la reproducción.
        resumed.Should().BeFalse();
        raised.Should().Be(2);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
        player.CurrentSource.Should().BeNull();
        viewModel.InlineSource.Should().Be(NewsUri.AbsoluteUri);
    }

    // Pauta 26: cuando ExoPlayer falla (p. ej. códec sin decodificador
    // en el dispositivo, como los canales M+), el usuario ve un mensaje
    // claro en vez de una pantalla en negro: antes el fallo nunca
    // llegaba a la UI porque nada escuchaba MediaFailed.
    [Fact]
    public async Task Should_ShowPlaybackError_When_ReportPlaybackFailureIsCalled()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, _) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        await player.PlayChannelAsync(channel, TestContext.Current.CancellationToken);

        player.ReportPlaybackFailure("Decoder init failed.");

        player.HasError.Should().BeTrue();
        player.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        player.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task Should_ClearPlaybackError_When_ReportPlaybackOpenedIsCalled()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, _) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        await player.PlayChannelAsync(channel, TestContext.Current.CancellationToken);
        player.ReportPlaybackFailure("Decoder init failed.");

        player.ReportPlaybackOpened();

        player.HasError.Should().BeFalse();
        player.ErrorMessage.Should().BeNull();
        player.IsBusy.Should().BeFalse();
    }

    // Pauta 31: al abrir el reproductor el spinner está activo mientras
    // ExoPlayer almacena en búfer, y se apaga al abrir el stream; si un
    // canal falla y se elige otro, el error anterior no se queda.
    [Fact]
    public async Task Should_BeBusyUntilOpened_When_NewChannelStartsPlaying()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, _) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];

        await player.PlayChannelAsync(channel, TestContext.Current.CancellationToken);

        player.IsBusy.Should().BeTrue();

        player.ReportPlaybackOpened();

        player.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task Should_ClearPlaybackError_When_NewChannelPlaysAfterFailure()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, _) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel first = viewModel.VisibleChannels[0];
        ChannelItemViewModel second = viewModel.VisibleChannels[1];
        await player.PlayChannelAsync(first, TestContext.Current.CancellationToken);
        player.ReportPlaybackFailure("Decoder init failed.");

        await player.PlayChannelAsync(second, TestContext.Current.CancellationToken);

        player.HasError.Should().BeFalse();
        player.ErrorMessage.Should().BeNull();
        player.IsBusy.Should().BeTrue();
        player.CurrentChannel.Should().Be(second);
    }

    // Pauta 27: la salida del reproductor es la ruta absoluta de la
    // sección de origen, nunca un Pop relativo.
    [Fact]
    public void Should_ReturnOriginRoute_When_ResolvingExitRouteWithChannelsOrigin() =>
        PlayerViewModel.ResolveExitRoute(PlayerViewModel.RouteForOriginPage("ChannelsPage"))
            .Should().Be("//ChannelsPage");

    [Fact]
    public void Should_ReturnOriginRoute_When_ResolvingExitRouteWithHomeOrigin() =>
        PlayerViewModel.ResolveExitRoute(PlayerViewModel.RouteForOriginPage("HomePage"))
            .Should().Be("//HomePage");

    [Fact]
    public void Should_ReturnOriginRoute_When_ResolvingExitRouteWithGuideOrigin() =>
        PlayerViewModel.ResolveExitRoute(PlayerViewModel.RouteForOriginPage("GuidePage"))
            .Should().Be("//GuidePage");

    [Fact]
    public void Should_ReturnChannelsRoute_When_ResolvingExitRouteWithoutOrigin() =>
        PlayerViewModel.ResolveExitRoute(null).Should().Be("//ChannelsPage");

    [Fact]
    public void Should_ReturnChannelsRoute_When_ResolvingExitRouteWithBlankOrigin() =>
        PlayerViewModel.ResolveExitRoute("  ").Should().Be("//ChannelsPage");

    [Fact]
    public void Should_ReturnNull_When_OriginPageIsUnknown() =>
        PlayerViewModel.RouteForOriginPage("UnknownPage").Should().BeNull();

    // Pauta 54: la ruta de origen se calcula desde la pila sin reventar
    // aunque la pila no se pueda leer (null) o no tenga penúltima página.
    [Fact]
    public void Should_ReturnNull_When_OriginRouteStackIsNull() =>
        PlayerViewModel.OriginRouteFromPageTypeNames(null).Should().BeNull();

    [Fact]
    public void Should_ReturnNull_When_OriginRouteStackIsEmpty() =>
        PlayerViewModel.OriginRouteFromPageTypeNames([]).Should().BeNull();

    [Fact]
    public void Should_ReturnNull_When_OriginRouteStackHasOnlyThePlayerPage() =>
        PlayerViewModel.OriginRouteFromPageTypeNames(["PlayerPage"]).Should().BeNull();

    [Fact]
    public void Should_ReturnNull_When_OriginRouteStackPenultimateIsNull() =>
        PlayerViewModel.OriginRouteFromPageTypeNames([null, "PlayerPage"]).Should().BeNull();

    [Fact]
    public void Should_ReturnNull_When_OriginRouteStackPenultimateIsUnknown() =>
        PlayerViewModel.OriginRouteFromPageTypeNames(["UnknownPage", "PlayerPage"]).Should().BeNull();

    [Fact]
    public void Should_ReturnChannelsRoute_When_OriginRouteStackPenultimateIsChannels() =>
        PlayerViewModel.OriginRouteFromPageTypeNames(["ChannelsPage", "PlayerPage"]).Should().Be("//ChannelsPage");

    [Fact]
    public void Should_ReturnHomeRoute_When_OriginRouteStackPenultimateIsHome() =>
        PlayerViewModel.OriginRouteFromPageTypeNames(["HomePage", "PlayerPage"]).Should().Be("//HomePage");

    [Fact]
    public void Should_ReturnGuideRoute_When_OriginRouteStackPenultimateIsGuide() =>
        PlayerViewModel.OriginRouteFromPageTypeNames(["GuidePage", "PlayerPage"]).Should().Be("//GuidePage");

    // Pauta 76: atrás desde el reproductor de una película vuelve a
    // su ficha (Pop), no a Canales; igual desde episodio y «Ver todo».
    [Theory]
    [InlineData("MovieDetailPage")]
    [InlineData("EpisodeDetailPage")]
    [InlineData("MoviesAllPage")]
    [InlineData("SeriesDetailPage")]
    public void Should_ReturnPopRoute_When_OriginIsDetailPage(string originPage) =>
        PlayerViewModel.OriginRouteFromPageTypeNames(["MoviesPage", originPage, "PlayerPage"])
            .Should().Be("..");

    // Arreglo de David del 2026-12-15: atrás desde pantalla completa
    // abierta en Inicio iba a Canales, porque la pila de Shell no
    // incluye la raíz de la sección y el origen caía al defecto. La
    // ruta al reproductor lleva ahora el origen explícito.
    [Fact]
    public void Should_CarryHomeOrigin_When_BuildingPlayerRouteFromHome() =>
        PlayerViewModel.PlayerRoute("HomePage").Should().Be("PlayerPage?origin=HomePage");

    [Fact]
    public void Should_CarryGuideOrigin_When_BuildingPlayerRouteFromGuide() =>
        PlayerViewModel.PlayerRoute("GuidePage").Should().Be("PlayerPage?origin=GuidePage");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("UnknownPage")]
    public void Should_OmitOrigin_When_OriginPageIsUnknown(string? originPage) =>
        PlayerViewModel.PlayerRoute(originPage).Should().Be("PlayerPage");

    [Fact]
    public void Should_ReturnMoviesRoute_When_OriginRouteStackPenultimateIsMovies() =>
        PlayerViewModel.OriginRouteFromPageTypeNames(["MoviesPage", "PlayerPage"]).Should().Be("//MoviesPage");

    // Pauta 76: tras salir explícitamente, la página no reanuda sola
    // si vuelve a aparecer (entrar en Cine reabría el reproductor
    // parado en negro); solo un play nuevo lo levanta.
    [Fact]
    public async Task Should_NotResumeFullscreen_When_PlayerWasExitedExplicitly()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        await player.PlayChannelAsync(channel, TestContext.Current.CancellationToken);
        coordinator.IsPlaying.Should().BeTrue();

        player.ExitFullscreen();

        coordinator.IsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        player.CurrentSource.Should().BeNull();
        player.ResumeFullscreen().Should().BeFalse();
        coordinator.IsPlaying.Should().BeFalse();

        await player.PlayChannelAsync(channel, TestContext.Current.CancellationToken);

        coordinator.IsPlaying.Should().BeTrue();
        player.CurrentSource.Should().Be(NewsUri.AbsoluteUri);
    }

    // Pauta 55: InlineIsPlaying es el estado que se liga al IsPlaying
    // del ExoPlayerView; al pausar pasa a false (el manejador pausa el
    // reproductor nativo de verdad) conservando la fuente.
    [Fact]
    public async Task Should_ClearInlineIsPlaying_When_PauseInlineIsCalled()
    {
        (ChannelsViewModel viewModel, _, _) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        viewModel.PlayInlineCommand.Execute(channel);
        viewModel.InlineIsPlaying.Should().BeTrue();

        viewModel.PauseInline();

        viewModel.InlineIsPlaying.Should().BeFalse();
        viewModel.InlineSource.Should().Be(NewsUri.AbsoluteUri);
    }

    // Pauta 55: pausa y play desde los controles nativos de Inicio
    // sincronizan coordinador y ViewModel sin duplicar la reproducción.
    [Fact]
    public async Task Should_SyncInlineState_When_NativeControlsPauseAndPlay()
    {
        (ChannelsViewModel viewModel, _, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        viewModel.PlayInlineCommand.Execute(channel);

        viewModel.ReportInlineNativePlaybackState(playWhenReady: false);

        coordinator.IsPlaying.Should().BeFalse();
        viewModel.InlineIsPlaying.Should().BeFalse();
        viewModel.InlineSource.Should().Be(NewsUri.AbsoluteUri);

        viewModel.ReportInlineNativePlaybackState(playWhenReady: true);

        coordinator.IsPlaying.Should().BeTrue();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        viewModel.InlineIsPlaying.Should().BeTrue();
        viewModel.InlineChannel.Should().Be(channel);
        viewModel.InlineSource.Should().Be(NewsUri.AbsoluteUri);
    }

    // Pauta 55: al tomar el relevo pantalla completa, el reproductor
    // en línea queda en pausa (InlineIsPlaying false) y sin fuente, y
    // el de pantalla completa sonando; nunca los dos a la vez.
    [Fact]
    public async Task Should_KeepOnlyFullscreenPlaying_When_FullscreenTakesOverFromInline()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, _) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel inline = viewModel.VisibleChannels[0];
        ChannelItemViewModel fullscreen = viewModel.VisibleChannels[1];
        viewModel.PlayInlineCommand.Execute(inline);

        await player.PlayChannelAsync(fullscreen, TestContext.Current.CancellationToken);

        viewModel.InlineIsPlaying.Should().BeFalse();
        player.FullscreenIsPlaying.Should().BeTrue();
    }

    // Pauta 55: pausa nativa a pantalla completa y reanudación nativa.
    [Fact]
    public async Task Should_SyncFullscreenState_When_NativeControlsPauseAndPlay()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        await player.PlayChannelAsync(channel, TestContext.Current.CancellationToken);
        player.FullscreenIsPlaying.Should().BeTrue();

        player.ReportFullscreenNativePlaybackState(playWhenReady: false);

        coordinator.IsPlaying.Should().BeFalse();
        player.FullscreenIsPlaying.Should().BeFalse();
        player.CurrentSource.Should().Be(NewsUri.AbsoluteUri);

        player.ReportFullscreenNativePlaybackState(playWhenReady: true);

        coordinator.IsPlaying.Should().BeTrue();
        player.FullscreenIsPlaying.Should().BeTrue();
        player.CurrentChannel.Should().Be(channel);
    }

    private static ChannelItemViewModel Item(
        int number,
        string title,
        DomainContentKind kind) =>
        new(
            new Channel(
                number,
                title,
                new Uri($"https://example.test/{number}.m3u8"),
                null,
                "Series",
                kind,
                null,
                null),
            Substitute.For<ICommand>());

    // Revisión PR #7: si mientras se resuelve el siguiente
    // capítulo el usuario ya puso otra cosa, no se reproduce el
    // siguiente encima de su elección.
    [Fact]
    public async Task Should_NotPlayNextEpisode_When_SelectionChangedWhileResolving()
    {
        PlaylistCatalog catalog = TestCatalog.Catalog(
            TestCatalog.Entry(10, "Serie S01E01", new Uri("https://example.test/e1.m3u8"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(11, "Serie S01E02", new Uri("https://example.test/e2.m3u8"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null));
        IAppSettingsStore settingsStore = Substitute.For<IAppSettingsStore>();
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            CreatePlayback(catalog, settingsStore);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel episode = Item(10, "Serie S01E01", DomainContentKind.Episode);
        ChannelItemViewModel other = Item(99, "Otro canal", DomainContentKind.Live);
        coordinator.Play(PlaybackTarget.Fullscreen, episode);
        // La lectura del ajuste queda en vuelo hasta que el test
        // la suelta, como un await lento de verdad.
        var gate = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        settingsStore.GetAutoPlayNextEpisodeAsync(Arg.Any<CancellationToken>())
            .Returns(gate.Task);

        Task<bool> pending = viewModel.TryPlayNextEpisodeAsync(
            episode,
            PlaybackTarget.Fullscreen,
            onlyIfAutoPlayEnabled: true,
            TestContext.Current.CancellationToken);
        coordinator.Play(PlaybackTarget.Fullscreen, other);
        gate.SetResult(true);
        bool advanced = await pending;

        advanced.Should().BeFalse();
        coordinator.CurrentChannel.Should().Be(other);
        coordinator.IsPlaying.Should().BeTrue();
        player.CurrentChannel.Should().Be(other);
    }

    // Revisión PR #7: parar pantalla completa cuando Inicio ya
    // tiene el relevo no para lo que suena en línea.
    [Fact]
    public async Task Should_KeepInlinePlaying_When_StopFullscreenAfterInlineTakeover()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel fullscreen = viewModel.VisibleChannels[0];
        ChannelItemViewModel inline = viewModel.VisibleChannels[1];
        await player.PlayChannelAsync(fullscreen, TestContext.Current.CancellationToken);
        viewModel.PlayInlineCommand.Execute(inline);

        player.StopFullscreen();

        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.IsPlaying.Should().BeTrue();
        coordinator.CurrentChannel.Should().Be(inline);
        viewModel.InlineSource.Should().Be(SportUri.AbsoluteUri);
        player.CurrentChannel.Should().BeNull();
        player.CurrentSource.Should().BeNull();
        player.NowPlaying.Should().BeNull();
    }

    // Revisión PR #7: ni la posición de un directo ni un 0 sin
    // duración pisan la posición a retomar de un VOD.
    [Fact]
    public async Task Should_KeepResumePosition_When_ReportingLiveOrZeroPosition()
    {
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel movie = Item(50, "Peli", DomainContentKind.Movie);
        coordinator.Play(PlaybackTarget.Fullscreen, movie);
        coordinator.ReportPosition(movie, TimeSpan.FromMinutes(12));

        player.ReportFullscreenPosition(TimeSpan.Zero, TimeSpan.Zero);
        coordinator.SavedPosition.Should().Be(TimeSpan.FromMinutes(12));

        player.ReportFullscreenPosition(
            TimeSpan.FromMinutes(13),
            TimeSpan.FromMinutes(90));
        coordinator.SavedPosition.Should().Be(TimeSpan.FromMinutes(13));

        coordinator.Play(PlaybackTarget.Inline, movie);
        viewModel.ReportInlinePosition(TimeSpan.Zero, TimeSpan.Zero);
        coordinator.SavedPosition.Should().Be(TimeSpan.FromMinutes(13));

        ChannelItemViewModel live = Item(51, "La 1", DomainContentKind.Live);
        coordinator.Play(PlaybackTarget.Fullscreen, live);
        player.ReportFullscreenPosition(TimeSpan.FromMinutes(5), TimeSpan.Zero);
        coordinator.SavedPosition.Should().BeNull();
    }

    // Revisión PR #7: la posición a retomar se notifica antes de
    // asignar la fuente, porque el binding la carga
    // sincrónicamente y lee la posición ya notificada.
    [Fact]
    public async Task Should_NotifyResumePositionBeforeSource_When_PlayingFullscreen()
    {
        (_, PlayerViewModel player, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        var order = new List<string>();
        player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PlayerViewModel.FullscreenResumePosition)
                or nameof(PlayerViewModel.CurrentSource))
            {
                order.Add(e.PropertyName);
            }
        };

        coordinator.Play(
            PlaybackTarget.Fullscreen,
            Item(50, "Peli", DomainContentKind.Movie));

        order.Should().Equal(
            nameof(PlayerViewModel.FullscreenResumePosition),
            nameof(PlayerViewModel.CurrentSource));
    }

    // Decisión de David (revisión PR #7): cambiar desde el panel
    // lateral guarda historial igual que desde Canales.
    [Fact]
    public async Task Should_RecordHistory_When_PlayingFromPlayerSidebar()
    {
        IHistoryStore historyStore = Substitute.For<IHistoryStore>();
        (ChannelsViewModel viewModel, _, PlaybackCoordinator coordinator) =
            CreatePlayback(history: historyStore);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[1];

        bool played = await viewModel.PlayFromPlayerSidebarAsync(
            channel,
            TestContext.Current.CancellationToken);

        played.Should().BeTrue();
        coordinator.CurrentChannel.Should().Be(channel);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Fullscreen);
        await historyStore.Received(1).AddAsync(
            SportUri,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_PlayFromSidebar_When_RecordingHistoryFails()
    {
        IHistoryStore historyStore = Substitute.For<IHistoryStore>();
        historyStore.AddAsync(Arg.Any<Uri>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("Sin disco.")));
        (ChannelsViewModel viewModel, _, PlaybackCoordinator coordinator) =
            CreatePlayback(history: historyStore);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];

        bool played = await viewModel.PlayFromPlayerSidebarAsync(
            channel,
            TestContext.Current.CancellationToken);

        played.Should().BeTrue();
        coordinator.CurrentChannel.Should().Be(channel);
        coordinator.IsPlaying.Should().BeTrue();
    }

    // Decisión de David (revisión PR #7): si termina la película
    // es como darle al stop, se deselecciona.
    [Fact]
    public async Task Should_ClearSelection_When_MovieEndsInline()
    {
        (ChannelsViewModel viewModel, _, PlaybackCoordinator coordinator) =
            await CreateLoadedPlaybackAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel movie = Item(50, "Peli", DomainContentKind.Movie);
        coordinator.Play(PlaybackTarget.Inline, movie);
        coordinator.ReportPosition(movie, TimeSpan.FromMinutes(90));

        await viewModel.HandleInlinePlaybackEndedAsync(TestContext.Current.CancellationToken);

        coordinator.CurrentChannel.Should().BeNull();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        coordinator.IsPlaying.Should().BeFalse();
        coordinator.SavedPosition.Should().BeNull();
        viewModel.InlineChannel.Should().BeNull();
    }

    [Fact]
    public async Task Should_ClearSelection_When_LastEpisodeEndsFullscreen()
    {
        PlaylistCatalog catalog = TestCatalog.Catalog(
            TestCatalog.Entry(10, "Serie S01E01", new Uri("https://example.test/e1.m3u8"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null));
        IAppSettingsStore settingsStore = Substitute.For<IAppSettingsStore>();
        settingsStore.GetAutoPlayNextEpisodeAsync(Arg.Any<CancellationToken>()).Returns(true);
        (ChannelsViewModel viewModel, PlayerViewModel player, PlaybackCoordinator coordinator) =
            CreatePlayback(catalog, settingsStore);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel episode = Item(10, "Serie S01E01", DomainContentKind.Episode);
        coordinator.Play(PlaybackTarget.Fullscreen, episode);

        PlaybackEndedOutcome outcome = await viewModel.HandlePlaybackEndedAsync(
            episode,
            PlaybackTarget.Fullscreen,
            TestContext.Current.CancellationToken);

        outcome.Should().Be(PlaybackEndedOutcome.StoppedAndCleared);
        coordinator.CurrentChannel.Should().BeNull();
        player.CurrentChannel.Should().BeNull();
        player.CurrentSource.Should().BeNull();
    }

    [Fact]
    public async Task Should_PauseAtEnd_When_EpisodeHasNextAndAutoPlayIsOff()
    {
        PlaylistCatalog catalog = TestCatalog.Catalog(
            TestCatalog.Entry(10, "Serie S01E01", new Uri("https://example.test/e1.m3u8"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(11, "Serie S01E02", new Uri("https://example.test/e2.m3u8"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null));
        IAppSettingsStore settingsStore = Substitute.For<IAppSettingsStore>();
        settingsStore.GetAutoPlayNextEpisodeAsync(Arg.Any<CancellationToken>()).Returns(false);
        (ChannelsViewModel viewModel, _, PlaybackCoordinator coordinator) =
            CreatePlayback(catalog, settingsStore);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel episode = Item(10, "Serie S01E01", DomainContentKind.Episode);
        coordinator.Play(PlaybackTarget.Inline, episode);

        PlaybackEndedOutcome outcome = await viewModel.HandlePlaybackEndedAsync(
            episode,
            PlaybackTarget.Inline,
            TestContext.Current.CancellationToken);

        outcome.Should().Be(PlaybackEndedOutcome.PausedAtEnd);
        coordinator.CurrentChannel.Should().Be(episode);
        coordinator.IsPlaying.Should().BeFalse();
    }

    [Fact]
    public async Task Should_AdvanceToNextEpisode_When_EpisodeEndsAndAutoPlayIsOn()
    {
        PlaylistCatalog catalog = TestCatalog.Catalog(
            TestCatalog.Entry(10, "Serie S01E01", new Uri("https://example.test/e1.m3u8"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null),
            TestCatalog.Entry(11, "Serie S01E02", new Uri("https://example.test/e2.m3u8"), null, "Series", AmiIptvParser.ContentKind.Episode, null, null));
        IAppSettingsStore settingsStore = Substitute.For<IAppSettingsStore>();
        settingsStore.GetAutoPlayNextEpisodeAsync(Arg.Any<CancellationToken>()).Returns(true);
        (ChannelsViewModel viewModel, _, PlaybackCoordinator coordinator) =
            CreatePlayback(catalog, settingsStore);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel episode = Item(10, "Serie S01E01", DomainContentKind.Episode);
        coordinator.Play(PlaybackTarget.Inline, episode);

        PlaybackEndedOutcome outcome = await viewModel.HandlePlaybackEndedAsync(
            episode,
            PlaybackTarget.Inline,
            TestContext.Current.CancellationToken);

        outcome.Should().Be(PlaybackEndedOutcome.AdvancedToNextEpisode);
        coordinator.CurrentChannel.Should().NotBeNull();
        coordinator.CurrentChannel!.Channel.Number.Should().Be(11);
        coordinator.IsPlaying.Should().BeTrue();
    }
}
