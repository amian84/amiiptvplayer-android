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
using NSubstitute.ExceptionExtensions;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.ViewModels;

// Pantalla de arranque (pauta 39): pasos visibles, carga real de la
// lista (la EPG va en segundo plano, pauta 58) y salida a la app con
// o sin error.
public sealed class StartupViewModelTests
{
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");
    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, null);
    // «Ahora» del FakeTimeProvider inyectado en ChannelsViewModel: la
    // guía en caché se fecha respecto a él, no a la fecha de
    // ejecución, para que el test no caduque con el calendario.
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset GuideLoadedAt = Now.AddHours(-1);

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IEpgService _epgService = Substitute.For<IEpgService>();
    private readonly IEpgMatchStore _epgMatchStore = Substitute.For<IEpgMatchStore>();
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
    private readonly IChannelVariantPicker _variantPicker = Substitute.For<IChannelVariantPicker>();
    private readonly IPlaylistLoader _loader = Substitute.For<IPlaylistLoader>();

    private StartupViewModel CreateViewModel(EpgGuide? cachedGuide = null)
    {
        _loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(TestCatalog.Catalog(TestCatalog.Entry(1, "La 1", new Uri("https://example.test/la1.m3u8"), null, "General", AmiIptvParser.ContentKind.Live, null, null),
                TestCatalog.Entry(2, "Zorro", new Uri("https://example.test/zorro.mp4"), null, "Cine", AmiIptvParser.ContentKind.Movie, null, null)));
        var service = new PlaylistService(_loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        // Intervalo amplio y reloj falso fijo: la guía en caché no se
        // refresca en el arranque y el test no depende de la fecha de
        // ejecución.
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(8760);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(cachedGuide);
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
            new FakeTimeProvider(Now),
            _epgDiagnosticsStore,
            _variantPicker,
            playbackCoordinator,
            NullLogService.Instance));
        return new StartupViewModel(
            channels,
            _playlistStore,
            NullLogger<StartupViewModel>.Instance,
            "1.0.0",
            NullLogService.Instance);
    }

    private static EpgGuide EmptyGuide() =>
        new(new Dictionary<string, IReadOnlyList<EpgProgramme>>(), GuideLoadedAt);

    [Fact]
    public async Task Should_MarkAllStepsDoneAndRaiseLoadCompleted_When_PlaylistAndEpgLoad()
    {
        StartupViewModel viewModel = CreateViewModel(EmptyGuide());
        bool completed = false;
        viewModel.LoadCompleted += (_, _) => completed = true;

        await viewModel.StartAsync(TestContext.Current.CancellationToken);

        viewModel.IsInitializingDone.Should().BeTrue();
        viewModel.IsPlaylistDone.Should().BeTrue();
        viewModel.IsEpgDone.Should().BeTrue();
        viewModel.IsBusy.Should().BeFalse();
        viewModel.HasError.Should().BeFalse();
        viewModel.CanContinue.Should().BeFalse();
        viewModel.CurrentStepText.Should().Be("Listo");
        completed.Should().BeTrue();
    }

    [Fact]
    public async Task Should_CompleteWithoutEpg_When_NoCachedGuide()
    {
        StartupViewModel viewModel = CreateViewModel(cachedGuide: null);
        bool completed = false;
        viewModel.LoadCompleted += (_, _) => completed = true;

        await viewModel.StartAsync(TestContext.Current.CancellationToken);

        // Sin EPG la app abre igual: se marca el paso (la EPG va en
        // segundo plano) sin error y sin bloquear el arranque.
        viewModel.IsEpgDone.Should().BeTrue();
        viewModel.HasError.Should().BeFalse();
        viewModel.IsBusy.Should().BeFalse();
        completed.Should().BeTrue();
    }

    [Fact]
    public async Task Should_ShowNoPlaylistState_When_NoActivePlaylist()
    {
        StartupViewModel viewModel = CreateViewModel();
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns((SavedPlaylist?)null);
        bool completed = false;
        viewModel.LoadCompleted += (_, _) => completed = true;

        await viewModel.StartAsync(TestContext.Current.CancellationToken);

        viewModel.HasNoPlaylist.Should().BeTrue();
        viewModel.CanContinue.Should().BeTrue();
        viewModel.IsBusy.Should().BeFalse();
        completed.Should().BeFalse();
        await _loader.DidNotReceive().LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>());

        viewModel.ContinueCommand.Execute(null);

        completed.Should().BeTrue();
    }

    [Fact]
    public async Task Should_ShowErrorAndAllowContinue_When_PlaylistLoadFails()
    {
        StartupViewModel viewModel = CreateViewModel();
        _loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>())
            .Throws(new HttpRequestException("boom"));
        bool completed = false;
        viewModel.LoadCompleted += (_, _) => completed = true;

        await viewModel.StartAsync(TestContext.Current.CancellationToken);

        viewModel.HasError.Should().BeTrue();
        viewModel.ErrorMessage.Should().Be(StartupViewModel.PlaylistLoadErrorMessage);
        viewModel.CanContinue.Should().BeTrue();
        viewModel.IsBusy.Should().BeFalse();
        completed.Should().BeFalse();

        viewModel.ContinueCommand.Execute(null);

        completed.Should().BeTrue();
    }

    // Pauta 58: la splash no espera a la EPG. Aunque obtener la guía
    // se quede bloqueado (descarga o deserialización lenta), el
    // arranque termina y se entra a la app; la EPG se aplica detrás.
    [Fact]
    public async Task Should_CompleteStartup_When_EpgLoadIsBlocked()
    {
        StartupViewModel viewModel = CreateViewModel();
        var guideGate = new TaskCompletionSource<EpgGuide?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _epgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(guideGate.Task);
        bool completed = false;
        viewModel.LoadCompleted += (_, _) => completed = true;

        await viewModel.StartAsync(TestContext.Current.CancellationToken);

        viewModel.IsEpgDone.Should().BeTrue();
        viewModel.HasError.Should().BeFalse();
        viewModel.IsBusy.Should().BeFalse();
        completed.Should().BeTrue();

        // Se libera la guía para que el enriquecimiento en segundo
        // plano termine y no quede colgando tras el test.
        guideGate.SetResult(null);
    }

    [Fact]
    public async Task Should_LoadPlaylistOnlyOnce_When_StartCalledTwice()
    {
        StartupViewModel viewModel = CreateViewModel();
        bool completions = false;
        viewModel.LoadCompleted += (_, _) => completions = true;

        await viewModel.StartAsync(TestContext.Current.CancellationToken);
        await viewModel.StartAsync(TestContext.Current.CancellationToken);

        await _loader.Received(1).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>());
        completions.Should().BeTrue();
    }

    [Fact]
    public void Should_NotRaiseLoadCompleted_When_ContinuePressedWithoutErrorOrNoPlaylist()
    {
        StartupViewModel viewModel = CreateViewModel();
        bool completed = false;
        viewModel.LoadCompleted += (_, _) => completed = true;

        viewModel.ContinueCommand.Execute(null);

        completed.Should().BeFalse();
    }

    // Doble toque en «Continuar»: LoadCompleted se lanza una sola vez.
    [Fact]
    public async Task Should_RaiseLoadCompletedOnce_When_ContinueIsPressedTwice()
    {
        StartupViewModel viewModel = CreateViewModel();
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns((SavedPlaylist?)null);
        int completions = 0;
        viewModel.LoadCompleted += (_, _) => completions++;
        await viewModel.StartAsync(TestContext.Current.CancellationToken);

        viewModel.ContinueCommand.Execute(null);
        viewModel.ContinueCommand.Execute(null);

        completions.Should().Be(1);
    }

    // Arranque cancelado: el spinner se baja y se puede reintentar.
    [Fact]
    public async Task Should_ResetBusyAndAllowRetry_When_StartIsCancelled()
    {
        StartupViewModel viewModel = CreateViewModel();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await viewModel.StartAsync(cancellation.Token);

        viewModel.IsBusy.Should().BeFalse();
        viewModel.HasError.Should().BeFalse();

        bool completed = false;
        viewModel.LoadCompleted += (_, _) => completed = true;
        await viewModel.StartAsync(TestContext.Current.CancellationToken);

        completed.Should().BeTrue();
        viewModel.IsBusy.Should().BeFalse();
    }
}
