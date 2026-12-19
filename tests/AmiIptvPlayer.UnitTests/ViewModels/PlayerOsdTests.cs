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

        osd.SetSelection("La 1", isLive: true, isPlaying: true);
        osd.UpdatePosition(TimeSpan.FromMinutes(5), TimeSpan.Zero);

        osd.IsLive.Should().BeTrue();
        osd.IsSeekEnabled.Should().BeFalse();
        osd.ShowNextEpisode.Should().BeFalse();
    }

    [Fact]
    public void Should_ShowSeekAndTimes_When_VodIsSelected()
    {
        var osd = new PlayerOsdViewModel();

        osd.SetSelection("Peli", isLive: false, isPlaying: true);
        osd.UpdatePosition(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(90));

        osd.IsSeekEnabled.Should().BeTrue();
        osd.PositionText.Should().Be("30:00");
        osd.RemainingText.Should().Be("-1:00:00 / 1:30:00");
    }

    [Fact]
    public void Should_ShowNextEpisodeButton_When_WithinLastTenSeconds()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Serie S01E01", isLive: false, isPlaying: true);
        osd.SetHasNextEpisode(true);

        osd.UpdatePosition(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(115));
        osd.ShowNextEpisode.Should().BeFalse();

        osd.UpdatePosition(TimeSpan.FromSeconds(106), TimeSpan.FromSeconds(115));
        osd.ShowNextEpisode.Should().BeTrue();
    }

    [Fact]
    public void Should_OfferTrackSettings_When_MultipleAudioOrSubtitlesExist()
    {
        var osd = new PlayerOsdViewModel();
        osd.SetSelection("Peli", isLive: false, isPlaying: true);

        osd.SetTracks(
            [new PlayerTrackOption("0:0", "Español", true)],
            []);
        osd.HasTrackSettings.Should().BeFalse();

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
        osd.HasTrackSettings.Should().BeTrue();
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
}
