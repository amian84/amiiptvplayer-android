using System.Windows.Input;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using NSubstitute;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.ViewModels;

// Pauta 51: OSD propio, stop frente a pausa, preferencias de
// pistas, siguiente episodio, ventana de la barra lateral y
// novedades por versión.
public sealed class PlayerOsdTests
{
    private static ChannelItemViewModel Item(
        int number,
        string title,
        DomainContentKind kind = DomainContentKind.Live) =>
        new(
            new Channel(
                number,
                title,
                new Uri($"https://example.test/{number}.m3u8"),
                null,
                "Grupo",
                kind,
                null,
                null),
            Substitute.For<ICommand>());

    [Fact]
    public void Should_ClearSelection_When_StopAndClearSelectionIsCalled()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = Item(1, "La 1");
        coordinator.Play(PlaybackTarget.Inline, channel);
        coordinator.ReportPosition(channel, TimeSpan.FromMinutes(3));

        coordinator.StopAndClearSelection();

        coordinator.CurrentChannel.Should().BeNull();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        coordinator.IsPlaying.Should().BeFalse();
        coordinator.SavedPosition.Should().BeNull();
    }

    [Fact]
    public void Should_KeepSelectionAndPosition_When_PausedOnTarget()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel movie = Item(2, "Peli", DomainContentKind.Movie);
        coordinator.Play(PlaybackTarget.Fullscreen, movie);
        coordinator.ReportPosition(movie, TimeSpan.FromMinutes(12));

        coordinator.PauseOnTarget(PlaybackTarget.Inline);

        coordinator.CurrentChannel.Should().Be(movie);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.IsPlaying.Should().BeFalse();
        coordinator.SavedPosition.Should().Be(TimeSpan.FromMinutes(12));
    }

    [Fact]
    public void Should_KeepPlaying_When_TransferredToInline()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = Item(1, "La 1");
        coordinator.Play(PlaybackTarget.Fullscreen, channel);

        coordinator.TransferTo(PlaybackTarget.Inline);

        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.IsPlaying.Should().BeTrue();
        coordinator.CurrentChannel.Should().Be(channel);
    }

    [Fact]
    public void Should_ShowLiveBadgeWithoutSeek_When_LiveChannelIsSelected()
    {
        var osd = new PlayerOsdViewModel();

        osd.SetSelection("La 1", isLive: true, isPlaying: true, entryNumber: 1);
        osd.UpdatePosition(TimeSpan.FromMinutes(5), TimeSpan.Zero);

        osd.IsLive.Should().BeTrue();
        osd.IsSeekEnabled.Should().BeFalse();
        osd.ShowNextEpisode.Should().BeFalse();
    }

    [Fact]
    public void Should_ShowSeekAndTimes_When_VodIsSelected()
    {
        var osd = new PlayerOsdViewModel();

        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.UpdatePosition(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(90));

        osd.IsSeekEnabled.Should().BeTrue();
        osd.PositionText.Should().Be("30:00");
        osd.RemainingText.Should().Be("-1:00:00 / 1:30:00");
    }

    [Fact]
    public void Should_ShowNextEpisodeButton_When_WithinLastTenSeconds()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Serie S01E01", isLive: false, isPlaying: true, entryNumber: 10);
        osd.SetHasNextEpisode(true);

        osd.UpdatePosition(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(115));
        osd.ShowNextEpisode.Should().BeFalse();

        osd.UpdatePosition(TimeSpan.FromSeconds(106), TimeSpan.FromSeconds(115));
        osd.ShowNextEpisode.Should().BeTrue();
    }

    [Fact]
    public void Should_OfferAudioAndSubtitleChoices_When_MultipleTracksExist()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);

        osd.SetTracks(
            [new PlayerTrackOption("0:0", "Español", true)],
            []);
        osd.HasAudioChoice.Should().BeFalse();
        osd.HasSubtitleChoice.Should().BeFalse();

        osd.SetTracks(
            [
                new PlayerTrackOption("0:0", "Español", true),
                new PlayerTrackOption("0:1", "Inglés", false),
            ],
            [
                new PlayerTrackOption(PlayerTrackOption.SubtitlesOffId, "Desactivados", true),
                new PlayerTrackOption("1:0", "Español", false),
            ]);
        osd.HasAudioChoice.Should().BeTrue();
        osd.HasSubtitleChoice.Should().BeTrue();
    }

    [Fact]
    public void Should_DefaultToSpanishAudioAndSubtitlesOff_When_PreferencesAreUnknown()
    {
        TrackLanguages.NormalizeAudioCode(null).Should().Be("es");
        TrackLanguages.NormalizeAudioCode("xx").Should().Be("es");
        TrackLanguages.NormalizeAudioCode("EN").Should().Be("en");
        TrackLanguages.NormalizeSubtitleCode(null).Should().Be("off");
        TrackLanguages.NormalizeSubtitleCode("es").Should().Be("es");
        TrackLanguages.LabelForTrackLanguage("spa").Should().Be("Español");
        TrackLanguages.LabelForTrackLanguage("en-US").Should().Be("Inglés");
    }

    [Fact]
    public void Should_NormalizeLanguageAliases_When_PreferencesUseTrackCodes()
    {
        // Los alias que entiende la etiqueta de pista también
        // valen como preferencia guardada: «spa» no cae al
        // defecto ni «eng» en subtítulos a desactivados.
        TrackLanguages.NormalizeAudioCode("spa").Should().Be("es");
        TrackLanguages.NormalizeAudioCode("es-ES").Should().Be("es");
        TrackLanguages.NormalizeAudioCode("eng").Should().Be("en");
        TrackLanguages.NormalizeSubtitleCode("spa").Should().Be("es");
        TrackLanguages.NormalizeSubtitleCode("es-ES").Should().Be("es");
        TrackLanguages.NormalizeSubtitleCode("eng").Should().Be("en");
        TrackLanguages.NormalizeSubtitleCode("off").Should().Be("off");
    }

    [Fact]
    public void Should_ResetPreviousContentData_When_SelectionIdentityChanges()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Serie S01E01", isLive: false, isPlaying: true, entryNumber: 10);
        osd.UpdatePosition(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(115));
        osd.SetHasNextEpisode(true);
        osd.SetTracks(
            [
                new PlayerTrackOption("0:0", "Español", true),
                new PlayerTrackOption("0:1", "Inglés", false),
            ],
            [
                new PlayerTrackOption(PlayerTrackOption.SubtitlesOffId, "Desactivados", true),
                new PlayerTrackOption("1:0", "Español", false),
            ]);
        osd.ToggleAudioListCommand.Execute(null);
        osd.IsAudioListVisible.Should().BeTrue();

        // Mismo título, otro episodio: la identidad manda.
        osd.SetSelection("Serie S01E01", isLive: false, isPlaying: true, entryNumber: 11);

        osd.PositionSeconds.Should().Be(0);
        osd.DurationSeconds.Should().Be(0);
        osd.HasNextEpisode.Should().BeFalse();
        osd.ShowNextEpisode.Should().BeFalse();
        osd.IsTrackListVisible.Should().BeFalse();
        osd.AudioTracks.Should().BeEmpty();
        osd.SubtitleTracks.Should().BeEmpty();
        osd.SelectedAudioTrack.Should().BeNull();
        osd.SelectedSubtitleTrack.Should().BeNull();
        osd.HasAudioChoice.Should().BeFalse();
        osd.HasSubtitleChoice.Should().BeFalse();
    }

    [Fact]
    public void Should_KeepContentData_When_SameSelectionPausesAndResumes()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.UpdatePosition(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(90));
        osd.SetTracks(
            [
                new PlayerTrackOption("0:0", "Español", true),
                new PlayerTrackOption("0:1", "Inglés", false),
            ],
            []);

        osd.SetSelection("Peli", isLive: false, isPlaying: false, entryNumber: 2);
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);

        osd.PositionSeconds.Should().Be(TimeSpan.FromMinutes(30).TotalSeconds);
        osd.DurationSeconds.Should().Be(TimeSpan.FromMinutes(90).TotalSeconds);
        osd.AudioTracks.Should().HaveCount(2);
        osd.SelectedAudioTrack.Should().NotBeNull();
    }

    [Fact]
    public void Should_CloseTrackList_When_TracksNoLongerOfferChoice()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.SetTracks(
            [
                new PlayerTrackOption("0:0", "Español", true),
                new PlayerTrackOption("0:1", "Inglés", false),
            ],
            []);
        osd.ToggleAudioListCommand.Execute(null);
        osd.IsAudioListVisible.Should().BeTrue();

        osd.SetTracks([new PlayerTrackOption("0:0", "Español", true)], []);

        osd.HasAudioChoice.Should().BeFalse();
        osd.IsTrackListVisible.Should().BeFalse();
    }

    [Fact]
    public void Should_ClampSeekAndIgnoreInvalidValues_When_SeekEnds()
    {
        var osd = new PlayerOsdViewModel();
        var seeks = new List<TimeSpan>();
        osd.SeekRequested += (_, position) => seeks.Add(position);
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.UpdatePosition(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(90));

        osd.BeginSeek();
        osd.EndSeek(double.NaN);
        osd.EndSeek(TimeSpan.FromMinutes(120).TotalSeconds);
        osd.EndSeek(-5);

        seeks.Should().Equal(TimeSpan.FromMinutes(90), TimeSpan.Zero);
        osd.PositionSeconds.Should().Be(0);
    }

    [Fact]
    public void Should_NotSeek_When_LiveChannelIsSelected()
    {
        var osd = new PlayerOsdViewModel();
        var seeks = new List<TimeSpan>();
        osd.SeekRequested += (_, position) => seeks.Add(position);
        osd.SetSelection("La 1", isLive: true, isPlaying: true, entryNumber: 1);

        osd.BeginSeek();
        osd.EndSeek(60);

        seeks.Should().BeEmpty();
    }

    // Doble toque (decisión de David del 2027-01-01): avanza
    // y retrocede el intervalo sin salir de la duración, y
    // enseña el OSD para que se vea el salto.
    [Fact]
    public void Should_SeekByIntervalClamped_When_DoubleTapSeekIsRequested()
    {
        var osd = new PlayerOsdViewModel();
        var seeks = new List<TimeSpan>();
        osd.SeekRequested += (_, position) => seeks.Add(position);
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.UpdatePosition(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(90));

        osd.SeekBy(TimeSpan.FromSeconds(10));
        osd.SeekBy(TimeSpan.FromSeconds(-60));

        osd.IsSeekFeedbackVisible.Should().BeTrue();
        osd.ShowSeekFeedbackLeft.Should().BeTrue();
        osd.SeekFeedbackText.Should().Be("◀◀ 60 s");
        seeks.Should().Equal(TimeSpan.FromSeconds(40), TimeSpan.Zero);
        osd.IsVisible.Should().BeTrue();
    }

    [Fact]
    public void Should_ReturnNextInSeason_When_EpisodeIsNotLast()
    {
        int? next = EpisodeNavigator.NextEntryNumber([[10, 11, 12], [20, 21]], 11);

        next.Should().Be(12);
    }

    [Fact]
    public void Should_ReturnFirstOfNextSeason_When_EpisodeEndsSeason()
    {
        int? next = EpisodeNavigator.NextEntryNumber([[10, 11], [], [20, 21]], 11);

        next.Should().Be(20);
    }

    [Fact]
    public void Should_ReturnNull_When_EpisodeIsLastOfSeries()
    {
        EpisodeNavigator.NextEntryNumber([[10], [20]], 20).Should().BeNull();
        EpisodeNavigator.NextEntryNumber([[10]], 99).Should().BeNull();
    }

    [Fact]
    public void Should_CycleGroupsWithTodosFirst_When_ArrowsAreUsed()
    {
        string[] groups = ["Todos", "Deportes", "Cine"];

        SidebarWindow.CycleGroup(groups, "Todos", 1).Should().Be("Deportes");
        SidebarWindow.CycleGroup(groups, "Cine", 1).Should().Be("Todos");
        SidebarWindow.CycleGroup(groups, "Todos", -1).Should().Be("Cine");
        SidebarWindow.CycleGroup(groups, "Ya no existe", 1).Should().Be("Todos");
    }

    [Fact]
    public void Should_PageWindow_When_MoreRowsRemain()
    {
        SidebarWindow.HasMore(total: 100, loaded: 40).Should().BeTrue();
        SidebarWindow.HasMore(total: 40, loaded: 40).Should().BeFalse();
        SidebarWindow.NextSkip(total: 100, loaded: 40).Should().Be(40);
        SidebarWindow.NextSkip(total: 30, loaded: 40).Should().Be(30);
    }

    [Fact]
    public void Should_SelectExactFile_When_RunningReleaseVersion()
    {
        var files = new Dictionary<string, string>
        {
            ["1.0.1"] = "# Novedades\n- Antes",
            ["1.0.2"] = "# Novedades\n- Ahora",
        };

        (string Version, string Markdown)? selected =
            ChangelogSelector.Select("1.0.2", files);

        selected.Should().NotBeNull();
        selected!.Value.Version.Should().Be("1.0.2");
        ChangelogSelector.Select("1.0.3", files).Should().BeNull();
    }

    [Fact]
    public void Should_SelectLatestFile_When_RunningDevelopmentBuild()
    {
        var files = new Dictionary<string, string>
        {
            ["1.0.1"] = "- Antes",
            ["1.0.2"] = "- Ahora",
        };

        (string Version, string Markdown)? selected =
            ChangelogSelector.Select("1.0.0-build.abc1234", files);

        selected.Should().NotBeNull();
        selected!.Value.Version.Should().Be("1.0.2");
    }

    [Fact]
    public void Should_TitleBuildAndReleaseDifferently_When_ShowingNews()
    {
        var files = new Dictionary<string, string> { ["1.0.2"] = "- Ahora" };

        ChangelogSelector.TitleFor("1.0.0-build.abc1234", "1.0.2", files)
            .Should().Be("Novedades de la build 1.0.0-build.abc1234");
        ChangelogSelector.TitleFor("1.0.2", "1.0.2", files)
            .Should().Be("Novedades de la versión 1.0.2 respecto a la versión anterior 1.0.1");
    }

    [Fact]
    public void Should_ShowNeutralText_When_VersionHasNoNewsFile()
    {
        var viewModel = new ChangelogViewModel("1.0.3", new Dictionary<string, string>());

        viewModel.Title.Should().Be("Novedades");
        viewModel.Body.Should().Be(ChangelogSelector.NoNewsText);
        viewModel.ChangelogVersion.Should().BeNull();
    }

    [Fact]
    public async Task Should_ClearUnreadDot_When_NewsAreOpened()
    {
        IAppSettingsStore store = Substitute.For<IAppSettingsStore>();
        store.GetLastReadChangelogVersionAsync(Arg.Any<CancellationToken>())
            .Returns("1.0.1");
        var viewModel = new ChangelogViewModel(
            "1.0.2",
            new Dictionary<string, string> { ["1.0.2"] = "# Novedades\n- Ahora" },
            store);

        await viewModel.RefreshUnreadStateAsync(TestContext.Current.CancellationToken);
        viewModel.HasUnreadNews.Should().BeTrue();

        await viewModel.MarkReadAsync(TestContext.Current.CancellationToken);

        viewModel.HasUnreadNews.Should().BeFalse();
        await store.Received(1).SaveLastReadChangelogVersionAsync(
            "1.0.2",
            Arg.Any<CancellationToken>());
        ChangelogSelector.IsUnread("1.0.3", "1.0.2").Should().BeTrue();
        ChangelogSelector.IsUnread("1.0.2", "1.0.2").Should().BeFalse();
    }

    [Fact]
    public void Should_FormatMarkdownAsBullets_When_ShowingNews()
    {
        string text = ChangelogSelector.ToDisplayText(
            "# Novedades de la versión 1.0.2\n\n- Uno\n- Dos\n");

        text.Should().Be("• Uno\n• Dos");
    }

    // Decisión de David (revisión PR #7): el botón se ve en los
    // últimos 10 s aunque el OSD esté oculto.
    [Fact]
    public void Should_ShowNextEpisodeButton_When_OsdIsHiddenInLastTenSeconds()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Serie S01E01", isLive: false, isPlaying: true, entryNumber: 10);
        osd.SetHasNextEpisode(true);
        osd.UpdatePosition(TimeSpan.FromSeconds(108), TimeSpan.FromSeconds(115));
        osd.Show();
        osd.ToggleVisible();

        osd.IsVisible.Should().BeFalse();
        osd.ShowNextEpisode.Should().BeTrue();
    }

    // Decisión de David (revisión PR #7): la preferencia de
    // Ajustes no se reaplica a la fuente cargada; vale para la
    // siguiente película o canal.
    [Fact]
    public void Should_NotApplySettingsChange_When_SourceIsLoaded()
    {
        TrackPreferencePolicy.ShouldApplySettingsChange(hasLoadedSource: true)
            .Should().BeFalse();
        TrackPreferencePolicy.ShouldApplySettingsChange(hasLoadedSource: false)
            .Should().BeTrue();
    }

    // Decisión de David (revisión PR #7): también la pantalla
    // dividida en horizontal pone pantalla completa, si Inicio
    // está visible, se vio en vertical y hay selección.
    [Fact]
    public void Should_EnterFullscreen_When_SplitScreenIsLandscape()
    {
        HomeFullscreenPolicy.ShouldEnterFullscreen(
                width: 1200,
                height: 600,
                pageVisible: true,
                seenPortraitWhileVisible: true,
                hasSelection: true)
            .Should().BeTrue();
        HomeFullscreenPolicy.ShouldEnterFullscreen(
                width: 1200,
                height: 600,
                pageVisible: false,
                seenPortraitWhileVisible: true,
                hasSelection: true)
            .Should().BeFalse();
        HomeFullscreenPolicy.ShouldEnterFullscreen(
                width: 1200,
                height: 600,
                pageVisible: true,
                seenPortraitWhileVisible: false,
                hasSelection: true)
            .Should().BeFalse();
        HomeFullscreenPolicy.ShouldEnterFullscreen(
                width: 600,
                height: 1200,
                pageVisible: true,
                seenPortraitWhileVisible: true,
                hasSelection: true)
            .Should().BeFalse();
    }

    // Decisión de David (revisión PR #7): una build posterior a
    // una release no repite sus novedades; sin cambios nuevos,
    // nada que enseñar ni puntito.
    [Fact]
    public void Should_NotRepeatReleaseNews_When_BuildFollowsPublishedVersion()
    {
        var files = new Dictionary<string, string>
        {
            ["1.1.0"] = "- Lo de la 1.1.0",
        };

        ChangelogSelector.Select("1.0.0-build.abc1234", files, publishedVersion: "1.1.0")
            .Should().BeNull();
        ChangelogSelector.Select("1.1.0", files, publishedVersion: "1.0.9")
            .Should().NotBeNull();
    }

    [Fact]
    public void Should_SelectNextVersionNews_When_BuildCarriesNewChanges()
    {
        var files = new Dictionary<string, string>
        {
            ["1.1.0"] = "- Lo de la 1.1.0",
            ["1.1.1"] = "- Lo nuevo desde la 1.1.0",
        };

        (string Version, string Markdown)? selected = ChangelogSelector.Select(
            "1.0.0-build.abc1234",
            files,
            publishedVersion: "1.1.0");

        selected.Should().NotBeNull();
        selected!.Value.Version.Should().Be("1.1.1");
        selected.Value.Markdown.Should().Contain("Lo nuevo");
    }

    [Fact]
    public void Should_NotShowNews_When_NextVersionFileHasNoChangesYet()
    {
        var files = new Dictionary<string, string>
        {
            ["1.1.1"] = "# Novedades de la versión 1.1.1\n",
        };

        ChangelogSelector.Select("1.0.0-build.abc1234", files, publishedVersion: "1.1.0")
            .Should().BeNull();
    }

    // La 1.1.0 tendrá como anterior la última 1.0.X publicada
    // (la mayor con archivo por debajo, 1.0.10 y no 1.0.9), y la
    // 1.1.1, la 1.1.0.
    [Fact]
    public void Should_NameLatestPreviousVersion_When_TitlingReleaseNews()
    {
        var files = new Dictionary<string, string>
        {
            ["1.0.9"] = "- Antes",
            ["1.0.10"] = "- Después",
            ["1.1.0"] = "- Ahora",
            ["1.1.1"] = "- Luego",
        };

        ChangelogSelector.TitleFor("1.1.0", "1.1.0", files)
            .Should().Be("Novedades de la versión 1.1.0 respecto a la versión anterior 1.0.10");
        ChangelogSelector.TitleFor("1.1.1", "1.1.1", files)
            .Should().Be("Novedades de la versión 1.1.1 respecto a la versión anterior 1.1.0");
    }

    // Decisión de David (revisión PR #7): puntito también en la
    // primera instalación, sin última leída guardada.
    [Fact]
    public async Task Should_ShowUnreadDot_When_FirstInstall()
    {
        IAppSettingsStore store = Substitute.For<IAppSettingsStore>();
        store.GetLastReadChangelogVersionAsync(Arg.Any<CancellationToken>())
            .Returns((string?)null);
        var viewModel = new ChangelogViewModel(
            "1.0.2",
            new Dictionary<string, string> { ["1.0.2"] = "# Novedades\n- Ahora" },
            store,
            publishedVersion: "1.0.1");

        await viewModel.RefreshUnreadStateAsync(TestContext.Current.CancellationToken);

        viewModel.HasUnreadNews.Should().BeTrue();
        viewModel.Title.Should()
            .Be("Novedades de la versión 1.0.2 respecto a la versión anterior 1.0.1");
    }

    // Pauta 82: audio y subtítulos por separado, cada icono abre
    // solo su lista y abrir una cierra la otra.
    [Fact]
    public void Should_OpenOnlyOneTrackList_When_TogglingAudioAndSubtitles()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.SetTracks(
            [
                new PlayerTrackOption("0:0", "Español", true),
                new PlayerTrackOption("0:1", "Inglés", false),
            ],
            [
                new PlayerTrackOption(PlayerTrackOption.SubtitlesOffId, "Desactivados", true),
                new PlayerTrackOption("1:0", "Español", false),
            ]);

        osd.ToggleAudioListCommand.Execute(null);
        osd.IsAudioListVisible.Should().BeTrue();
        osd.IsSubtitleListVisible.Should().BeFalse();

        osd.ToggleSubtitleListCommand.Execute(null);
        osd.IsAudioListVisible.Should().BeFalse();
        osd.IsSubtitleListVisible.Should().BeTrue();

        osd.ToggleSubtitleListCommand.Execute(null);
        osd.IsTrackListVisible.Should().BeFalse();
    }

    // Pauta 82: la lista enseña hasta cinco filas y el resto con
    // scroll, en vez de cortarse con la altura fija anterior.
    [Fact]
    public void Should_CapTrackListHeightAtFiveRows_When_ManyTracks()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.SetTracks(
            Enumerable.Range(0, 8)
                .Select(i => new PlayerTrackOption($"0:{i}", $"Audio {i}", i == 0))
                .ToList(),
            []);

        osd.ToggleAudioListCommand.Execute(null);

        osd.TrackListHeight.Should().Be(5 * PlayerOsdViewModel.TrackRowHeight);
    }

    [Fact]
    public void Should_CloseTrackList_When_TrackIsChosen()
    {
        var osd = new PlayerOsdViewModel();
        var chosen = new List<PlayerTrackOption>();
        osd.AudioTrackSelected += (_, track) => chosen.Add(track);
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.SetTracks(
            [
                new PlayerTrackOption("0:0", "Español", true),
                new PlayerTrackOption("0:1", "Inglés", false),
            ],
            []);
        osd.ToggleAudioListCommand.Execute(null);

        osd.SelectedAudioTrack = osd.AudioTracks[1];

        osd.IsTrackListVisible.Should().BeFalse();
        chosen.Should().Equal(osd.AudioTracks[1]);
    }

    // Decisión de David (revisión PR #10): tocar la pista que
    // ya está elegida también cierra la lista, sin reaplicarla.
    [Fact]
    public void Should_CloseTrackList_When_SelectedTrackIsTapped()
    {
        var osd = new PlayerOsdViewModel();
        var chosen = new List<PlayerTrackOption>();
        osd.SubtitleTrackSelected += (_, track) => chosen.Add(track);
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.SetTracks(
            [],
            [
                new PlayerTrackOption(PlayerTrackOption.SubtitlesOffId, "Desactivados", true),
                new PlayerTrackOption("1:0", "Español", false),
            ]);
        osd.ToggleSubtitleListCommand.Execute(null);

        osd.SubtitleTracks[0].TapCommand!.Execute(null);

        osd.IsTrackListVisible.Should().BeFalse();
        chosen.Should().BeEmpty();
    }

    // El toque en otra fila elige y cierra una sola vez, aunque
    // la selección del CollectionView llegue también.
    [Fact]
    public void Should_ChooseTrackOnce_When_OtherTrackRowIsTapped()
    {
        var osd = new PlayerOsdViewModel();
        var chosen = new List<PlayerTrackOption>();
        osd.AudioTrackSelected += (_, track) => chosen.Add(track);
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.SetTracks(
            [
                new PlayerTrackOption("0:0", "Español", true),
                new PlayerTrackOption("0:1", "Inglés", false),
            ],
            []);
        osd.ToggleAudioListCommand.Execute(null);

        osd.AudioTracks[1].TapCommand!.Execute(null);
        osd.SelectedAudioTrack = osd.AudioTracks[1];

        osd.IsTrackListVisible.Should().BeFalse();
        chosen.Should().Equal(osd.AudioTracks[1]);
    }

    // Pauta 82: sin elección el icono ni sale, y su comando no
    // abre una lista vacía sobre el vídeo.
    [Fact]
    public void Should_NotOpenTrackList_When_ThereIsNoChoice()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.SetTracks([new PlayerTrackOption("0:0", "Español", true)], []);

        osd.ToggleAudioListCommand.Execute(null);
        osd.ToggleSubtitleListCommand.Execute(null);

        osd.IsTrackListVisible.Should().BeFalse();
    }

    // Pauta 82: en el reproductor pequeño de Inicio la hoja
    // enseña tres filas (con cinco se salía del vídeo de 220 de
    // alto); el resto, con scroll.
    [Fact]
    public void Should_CapTrackListHeightAtThreeRows_When_Compact()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Peli", isLive: false, isPlaying: true, entryNumber: 2);
        osd.SetTracks(
            Enumerable.Range(0, 8)
                .Select(i => new PlayerTrackOption($"0:{i}", $"Audio {i}", i == 0))
                .ToList(),
            []);
        osd.SetMaxVisibleTrackRows(3);

        osd.ToggleAudioListCommand.Execute(null);

        osd.TrackListHeight.Should().Be(3 * PlayerOsdViewModel.TrackRowHeight);
    }
}
