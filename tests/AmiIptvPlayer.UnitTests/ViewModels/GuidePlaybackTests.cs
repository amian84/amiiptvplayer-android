using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.ViewModels;

// Pautas 42, 43 y 45: la Guía agrupa los canales repetidos como Canales
// (con el ajuste «Agrupar canales repetidos»), oculta los grupos de
// adultos cuando el ajuste está activado, pregunta la variante al
// reproducir un canal agrupado y toda su reproducción pasa por el
// reproductor único, sin dejar nada sonando al salir.
public sealed class GuidePlaybackTests
{
    private static readonly Uri La1Hd1080Uri = new("https://example.test/la1-hd1080.m3u8");
    private static readonly Uri La1HdUri = new("https://example.test/la1-hd.m3u8");
    private static readonly Uri Antena3HdUri = new("https://example.test/antena3-hd.m3u8");
    private static readonly Uri Antena3Uri = new("https://example.test/antena3.m3u8");
    private static readonly Uri XxxUri = new("https://example.test/cine-xxx.m3u8");
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    private static readonly DateTimeOffset FixedNow = new(2026, 12, 13, 16, 30, 0, TimeSpan.Zero);

    // Catálogo nuevo por test (sin estado mutable compartido).
    private static PlaylistCatalog SampleCatalog() => TestCatalog.Catalog(TestCatalog.Entry(1, "La 1 HD 1080", La1Hd1080Uri, null, "General", AmiIptvParser.ContentKind.Live, "la1.es", null),
            TestCatalog.Entry(2, "La 1 HD", La1HdUri, null, "General", AmiIptvParser.ContentKind.Live, "la1.es", null),
            TestCatalog.Entry(3, "Antena 3 HD", Antena3HdUri, null, "General", AmiIptvParser.ContentKind.Live, "antena3.es", null),
            TestCatalog.Entry(4, "Antena 3", Antena3Uri, null, "General", AmiIptvParser.ContentKind.Live, "antena3.es", null),
            TestCatalog.Entry(5, "Cine XXX", XxxUri, null, "CINE PELÍCULAS XXX", AmiIptvParser.ContentKind.Live, "xxx.es", null));

    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, null);

    private static EpgGuide LiveGuide()
    {
        DateTimeOffset now = FixedNow;
        DateTimeOffset start = now.AddHours(-1);
        DateTimeOffset end = now.AddHours(1);
        return new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["la1.es"] = [new EpgProgramme("la1.es", "Telediario", start, end, null, null, null)],
                ["antena3.es"] = [new EpgProgramme("antena3.es", "Noticias", start, end, null, null, null)],
                ["xxx.es"] = [new EpgProgramme("xxx.es", "Película", start, end, null, null, null)],
            },
            now);
    }

    private sealed record Setup(
        ChannelsViewModel Channels,
        GuideViewModel Guide,
        PlayerViewModel Player,
        PlaybackCoordinator Coordinator,
        IAppSettingsStore Settings,
        IChannelVariantPicker VariantPicker,
        IEpgService GuideEpgService);

    private static Setup CreateSetup(bool groupChannels, bool hideAdultContent, PlaylistCatalog? catalog = null, EpgGuide? cachedGuide = null)
    {
        IPlaylistStore playlistStore = Substitute.For<IPlaylistStore>();
        IFavouriteStore favouriteStore = Substitute.For<IFavouriteStore>();
        IHistoryStore historyStore = Substitute.For<IHistoryStore>();
        IAppSettingsStore appSettingsStore = Substitute.For<IAppSettingsStore>();
        IEpgService channelsEpgService = Substitute.For<IEpgService>();
        IEpgService guideEpgService = Substitute.For<IEpgService>();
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
        appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(groupChannels);
        appSettingsStore.GetHideAdultContentAsync(Arg.Any<CancellationToken>()).Returns(hideAdultContent);
        guideEpgService.GetCachedGuideAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(cachedGuide ?? LiveGuide());

        var coordinator = new PlaybackCoordinator();
        var player = new PlayerViewModel(coordinator, NullLogger<PlayerViewModel>.Instance);
        var channels = new ChannelsViewModel(new ChannelsViewModelDependencies(
            service,
            playlistStore,
            favouriteStore,
            historyStore,
            player,
            appSettingsStore,
            NullLogger<ChannelsViewModel>.Instance,
            channelsEpgService,
            epgMatchStore,
            new FakeTimeProvider(FixedNow),
            epgDiagnosticsStore,
            variantPicker,
            coordinator,
            NullLogService.Instance));
        var guide = new GuideViewModel(
            channels,
            guideEpgService,
            player,
            new FakeTimeProvider(FixedNow),
            NullLogger<GuideViewModel>.Instance,
            variantPicker);
        return new Setup(channels, guide, player, coordinator, appSettingsStore, variantPicker, guideEpgService);
    }

    private static async Task<Setup> CreateLoadedSetupAsync(
        bool groupChannels,
        bool hideAdultContent,
        PlaylistCatalog? catalog = null,
        EpgGuide? cachedGuide = null)
    {
        Setup setup = CreateSetup(groupChannels, hideAdultContent, catalog, cachedGuide);
        await setup.Guide.InitializeAsync(TestContext.Current.CancellationToken);
        return setup;
    }

    [Fact]
    public async Task Should_GroupGuideRows_When_ChannelsShareGroupKey()
    {
        Setup setup = await CreateLoadedSetupAsync(groupChannels: true, hideAdultContent: false);

        setup.Guide.Rows.Should().HaveCount(3);
        setup.Guide.Rows[0].Channel.Title.Should().Be("La 1 HD 1080");
        setup.Guide.Rows[0].Channel.Variants.Should().HaveCount(2);
        setup.Guide.Rows[1].Channel.Title.Should().Be("Antena 3 HD");
        setup.Guide.Rows[1].Channel.Variants.Should().HaveCount(2);
        setup.Guide.Rows[2].Channel.Title.Should().Be("Cine XXX");
        setup.Guide.Rows[2].Channel.Variants.Should().BeNull();
    }

    [Fact]
    public async Task Should_ShowSeparateGuideRows_When_GroupChannelsIsDisabled()
    {
        Setup setup = await CreateLoadedSetupAsync(groupChannels: false, hideAdultContent: false);

        setup.Guide.Rows.Should().HaveCount(5);
        setup.Guide.Rows[0].Channel.Title.Should().Be("La 1 HD 1080");
        setup.Guide.Rows[1].Channel.Title.Should().Be("La 1 HD");
        setup.Guide.Rows[2].Channel.Title.Should().Be("Antena 3 HD");
        setup.Guide.Rows[3].Channel.Title.Should().Be("Antena 3");
        setup.Guide.Rows[4].Channel.Title.Should().Be("Cine XXX");
        setup.Guide.Rows.Should().OnlyContain(row => row.Channel.Variants == null);
    }

    [Fact]
    public async Task Should_HideAdultGuideRows_When_HideAdultContentIsEnabled()
    {
        Setup setup = await CreateLoadedSetupAsync(groupChannels: true, hideAdultContent: true);

        setup.Guide.Rows.Should().HaveCount(2);
        setup.Guide.Rows[0].Channel.Title.Should().Be("La 1 HD 1080");
        setup.Guide.Rows[1].Channel.Title.Should().Be("Antena 3 HD");
        setup.Guide.GroupNames.Should().NotContain("CINE PELÍCULAS XXX");
        setup.Guide.GroupNames.Should().Contain("General");
    }

    [Fact]
    public async Task Should_ShowAdultGuideRows_When_HideAdultContentIsDisabled()
    {
        Setup setup = await CreateLoadedSetupAsync(groupChannels: true, hideAdultContent: false);

        setup.Guide.Rows.Should().HaveCount(3);
        setup.Guide.GroupNames.Should().Contain("CINE PELÍCULAS XXX");
    }

    [Fact]
    public async Task Should_ChooseVariantAndStopPlayback_When_NavigationToPlayerFails()
    {
        Setup setup = await CreateLoadedSetupAsync(groupChannels: true, hideAdultContent: false);
        ChannelItemViewModel chosenVariant = setup.Guide.Rows[0].Channel.Variants![1];
        setup.VariantPicker
            .PickVariantAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(1);
        setup.Guide.SelectedProgramme = setup.Guide.Rows[0].Programmes[0];

        // La navegación a PlayerPage falla en tests (sin Shell): la
        // variante elegida queda como canal actual, pero la
        // reproducción se para y el coordinador queda limpio, sin
        // «sonar» a pantalla completa sin página (OQ-3).
        await setup.Guide.PlaySelectedCommand.ExecuteAsync(null);

        await setup.VariantPicker.Received(1).PickVariantAsync(
            Arg.Is<IReadOnlyList<string>>(labels => labels.Count == 2),
            Arg.Any<CancellationToken>());
        setup.Guide.StatusMessage.Should().Be(PlayerViewModel.PlaybackErrorMessage);
        setup.Player.CurrentChannel.Should().Be(chosenVariant);
        setup.Player.CurrentSource.Should().BeNull();
        setup.Coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        setup.Coordinator.IsPlaying.Should().BeFalse();
    }

    [Fact]
    public async Task Should_NotPlay_When_VariantPickerIsCancelled()
    {
        Setup setup = await CreateLoadedSetupAsync(groupChannels: true, hideAdultContent: false);
        setup.VariantPicker
            .PickVariantAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<int?>(null));
        setup.Guide.SelectedProgramme = setup.Guide.Rows[0].Programmes[0];

        await setup.Guide.PlaySelectedCommand.ExecuteAsync(null);

        setup.Player.CurrentChannel.Should().BeNull();
        setup.Coordinator.IsPlaying.Should().BeFalse();
        setup.Coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
    }

    [Fact]
    public async Task Should_ShowPausedInline_When_GuidePlayerNavigationFails()
    {
        Setup setup = await CreateLoadedSetupAsync(groupChannels: true, hideAdultContent: false);
        ChannelItemViewModel played = setup.Guide.Rows[2].Channel;
        setup.Guide.SelectedProgramme = setup.Guide.Rows[2].Programmes[0];

        // La navegación a PlayerPage falla en tests (sin Shell): la
        // reproducción se para sola y el coordinador queda limpio,
        // con el canal conservado para reanudar (OQ-3).
        await setup.Guide.PlaySelectedCommand.ExecuteAsync(null);

        setup.Player.CurrentChannel.Should().Be(played);
        setup.Coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        setup.Coordinator.IsPlaying.Should().BeFalse();
        setup.Player.CurrentSource.Should().BeNull();

        // Ir a Inicio: seleccionado en pausa en línea (pauta 51,
        // sin autorreproducir), sin que quede nada sonando a
        // pantalla completa.
        bool resumed = setup.Channels.ResumeInline();

        resumed.Should().BeFalse();
        setup.Coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        setup.Coordinator.IsPlaying.Should().BeFalse();
        setup.Player.CurrentSource.Should().BeNull();
        setup.Channels.InlineSource.Should().Be(XxxUri.AbsoluteUri);
        setup.Channels.InlineChannel.Should().Be(played);
    }

    [Fact]
    public async Task Should_ResumeFullscreen_When_StopFullscreenWasCalled()
    {
        Setup setup = await CreateLoadedSetupAsync(groupChannels: true, hideAdultContent: false);
        ChannelItemViewModel played = setup.Guide.Rows[2].Channel;
        setup.Guide.SelectedProgramme = setup.Guide.Rows[2].Programmes[0];
        await setup.Guide.PlaySelectedCommand.ExecuteAsync(null);
        setup.Player.StopFullscreen();

        bool resumed = setup.Player.ResumeFullscreen();

        resumed.Should().BeTrue();
        setup.Player.CurrentChannel.Should().Be(played);
        setup.Player.CurrentSource.Should().Be(XxxUri.AbsoluteUri);
        setup.Coordinator.ActiveTarget.Should().Be(PlaybackTarget.Fullscreen);
        setup.Coordinator.IsPlaying.Should().BeTrue();
    }

    // Pauta 75: la parrilla empieza en el programa en emisión, sin
    // programas pasados, y la ficha del futuro lo dice como futuro.
    [Fact]
    public async Task Should_StartAtLiveProgramme_When_GuideHasPastProgrammes()
    {
        DateTimeOffset now = FixedNow;
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["la1.es"] =
                [
                    new EpgProgramme("la1.es", "Pasado", now.AddHours(-2), now.AddMinutes(-1), null, null, null),
                    new EpgProgramme("la1.es", "En emisión", now.AddMinutes(-30), now.AddMinutes(30), null, null, null),
                    new EpgProgramme("la1.es", "Futuro", now.AddMinutes(30), now.AddHours(2), null, null, null),
                ],
            },
            now);
        Setup setup = await CreateLoadedSetupAsync(
            groupChannels: true,
            hideAdultContent: false,
            cachedGuide: guide);

        // Con EPG cargada salen todos los canales: Antena 3 y Cine
        // XXX no casan con esta guía y llevan el placeholder.
        setup.Guide.Rows.Should().HaveCount(3);
        GuideRow row = setup.Guide.Rows[0];
        row.Programmes.Select(programme => programme.Title)
            .Should().Equal("En emisión", "Futuro");
        setup.Guide.Rows[1].Programmes.Should().ContainSingle()
            .Which.Title.Should().Be(GuideViewModel.NoEpgForChannelText);

        setup.Guide.SelectProgrammeCommand.Execute(row.Programmes[1]);

        setup.Guide.IsLiveSelected.Should().BeFalse();
        setup.Guide.SelectedProgrammeStatusText
            .Should().Be("Este programa aún no se está emitiendo.");
    }

    // Pauta 70: la parrilla solo crea las filas de la primera ventana
    // (20+20) y al hacer scroll pide las siguientes, sin construir las
    // 85 filas de golpe.
    [Fact]
    public async Task Should_CreateOnlyFirstRowWindow_When_GuideHasManyChannels()
    {
        DateTimeOffset now = FixedNow;
        var entries = new List<PlaylistEntry>(85);
        var programmes = new Dictionary<string, IReadOnlyList<EpgProgramme>>();
        for (int i = 1; i <= 85; i++)
        {
            string channelId = $"canal{i}.es";
            entries.Add(TestCatalog.Entry(
                i,
                $"Canal {i:00}",
                new Uri($"https://example.test/canal-{i:00}.m3u8"),
                null,
                "General",
                AmiIptvParser.ContentKind.Live,
                channelId,
                null));
            programmes[channelId] =
            [
                new EpgProgramme(channelId, $"Programa {i:00}", now.AddHours(-1), now.AddHours(1), null, null, null),
            ];
        }

        Setup setup = await CreateLoadedSetupAsync(
            groupChannels: true,
            hideAdultContent: false,
            TestCatalog.Catalog(entries.ToArray()),
            new EpgGuide(programmes, now));

        setup.Guide.Rows.Should().HaveCount(GuideViewModel.RowWindowSize);
        setup.Guide.Rows[0].Channel.Title.Should().Be("Canal 01");

        await setup.Guide.LoadMoreRowsCommand.ExecuteAsync(null);

        setup.Guide.Rows.Should().HaveCount(80);

        await setup.Guide.LoadMoreRowsCommand.ExecuteAsync(null);

        setup.Guide.Rows.Should().HaveCount(85);
    }

    [Fact]
    public async Task Should_ClearSelection_When_GuideIsReloaded()
    {
        Setup setup = await CreateLoadedSetupAsync(groupChannels: true, hideAdultContent: false);
        setup.Guide.SelectProgrammeCommand.Execute(setup.Guide.Rows[0].Programmes[0]);
        setup.Guide.SelectedChannelTitle.Should().NotBeNullOrWhiteSpace();
        setup.Guide.IsLiveSelected.Should().BeTrue();

        await setup.Guide.ReloadAsync(TestContext.Current.CancellationToken);

        setup.Guide.HasSelection.Should().BeFalse();
        setup.Guide.SelectedProgramme.Should().BeNull();
        setup.Guide.SelectedChannelTitle.Should().BeNull();
        setup.Guide.IsLiveSelected.Should().BeFalse();
    }
    // Decisión de David: con la EPG descargada la Guía muestra todos
    // los canales aunque no case ninguno, con el texto de no
    // encontrado a la derecha; el scroll pagina igual.
    [Fact]
    public async Task Should_ShowAllChannelsWithPlaceholder_When_NoChannelMatchesDownloadedGuide()
    {
        DateTimeOffset now = FixedNow;
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["otra.cosa"] =
                [
                    new EpgProgramme("otra.cosa", "Otro", now.AddHours(-1), now.AddHours(1), null, null, null),
                ],
            },
            now);
        Setup setup = await CreateLoadedSetupAsync(
            groupChannels: true,
            hideAdultContent: false,
            cachedGuide: guide);

        setup.Guide.HasEpg.Should().BeTrue();
        setup.Guide.Rows.Should().HaveCount(3);
        setup.Guide.Rows.Should().OnlyContain(row =>
            row.Programmes.Count == 1
            && row.Programmes[0].Title == "EPG no encontrado para este canal"
            && row.Programmes[0].PlaceholderText == GuideViewModel.NoEpgForChannelText);
        setup.Guide.StatusMessage.Should().BeNull();

        setup.Guide.SelectProgrammeCommand.Execute(setup.Guide.Rows[0].Programmes[0]);

        setup.Guide.SelectedProgrammeInfo.Should().Be("EPG no encontrado para este canal");
        setup.Guide.IsLiveSelected.Should().BeFalse();
    }

    // El bloque de un programa largo se recorta a la ventana visible
    // [ahora, +4 h]: 3 dp por minuto visible.
    [Fact]
    public async Task Should_ClipProgrammeWidth_When_ProgrammeExceedsVisibleWindow()
    {
        DateTimeOffset now = FixedNow;
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["la1.es"] =
                [
                    new EpgProgramme("la1.es", "Maratón", now.AddHours(-2), now.AddHours(10), null, null, null),
                    new EpgProgramme("la1.es", "Tarde", now.AddHours(1), now.AddHours(9), null, null, null),
                ],
            },
            now);
        Setup setup = await CreateLoadedSetupAsync(
            groupChannels: true,
            hideAdultContent: false,
            cachedGuide: guide);

        GuideRow row = setup.Guide.Rows[0];
        row.Programmes[0].Width.Should().Be(4 * 60 * 3);
        row.Programmes[0].Offset.Should().Be(0);
        row.Programmes[1].Width.Should().Be(3 * 60 * 3);
        row.Programmes[1].Offset.Should().Be(60 * 3);
    }
    // Regla de David: si hay un refresco de guía en proceso, los
    // siguientes se ignoran hasta que termine.
    [Fact]
    public async Task Should_IgnoreGuideRefresh_When_RefreshAlreadyInProgress()
    {
        Setup setup = await CreateLoadedSetupAsync(groupChannels: true, hideAdultContent: false);
        var gate = new TaskCompletionSource<Result<EpgGuide>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        setup.GuideEpgService.RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>())
            .Returns(gate.Task);

        Task first = setup.Guide.RefreshCommand.ExecuteAsync(null);
        await setup.Guide.RefreshCommand.ExecuteAsync(null);

        first.IsCompleted.Should().BeFalse();
        await setup.GuideEpgService.Received(1)
            .RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());

        gate.SetResult(Result.Success(LiveGuide()));
        await first;
    }
}
