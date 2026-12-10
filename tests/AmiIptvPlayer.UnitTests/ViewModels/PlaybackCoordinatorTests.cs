using System.Windows.Input;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using NSubstitute;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.ViewModels;

public sealed class PlaybackCoordinatorTests
{
    private static ChannelItemViewModel ChannelItem(string title, string url) =>
        new(
            new Channel(1, title, new Uri(url), null, "News", DomainContentKind.Live, null, null),
            Substitute.For<ICommand>());

    [Fact]
    public void Should_SetTargetChannelAndPlaying_When_PlayIsCalled()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");

        coordinator.Play(PlaybackTarget.Inline, channel);

        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
        coordinator.IsPlaying.Should().BeTrue();
    }

    [Fact]
    public void Should_SwitchTargetAndChannel_When_PlayIsCalledOnAnotherTarget()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel inline = ChannelItem("News One", "https://example.test/news-one.m3u8");
        ChannelItemViewModel fullscreen = ChannelItem("Sport One", "https://example.test/sport-one.m3u8");
        coordinator.Play(PlaybackTarget.Inline, inline);

        coordinator.Play(PlaybackTarget.Fullscreen, fullscreen);

        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Fullscreen);
        coordinator.CurrentChannel.Should().Be(fullscreen);
        coordinator.IsPlaying.Should().BeTrue();
    }

    [Fact]
    public void Should_RaisePlaybackChanged_When_PlayIsCalled()
    {
        var coordinator = new PlaybackCoordinator();
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");

        coordinator.Play(PlaybackTarget.Inline, channel);

        raised.Should().Be(1);
    }

    [Fact]
    public void Should_KeepChannelAndStopPlaying_When_PauseIsCalled()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Inline, channel);

        coordinator.Pause(PlaybackTarget.Inline);

        coordinator.IsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
    }

    [Fact]
    public void Should_DoNothing_When_PauseIsCalledForInactiveTarget()
    {
        var coordinator = new PlaybackCoordinator();
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Inline, channel);

        coordinator.Pause(PlaybackTarget.Fullscreen);

        coordinator.IsPlaying.Should().BeTrue();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        raised.Should().Be(1);
    }

    [Fact]
    public void Should_ResumeSameChannel_When_ResumeIsCalledAfterPause()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Inline, channel);
        coordinator.Pause(PlaybackTarget.Inline);

        coordinator.ResumePlayback(PlaybackTarget.Inline);

        coordinator.IsPlaying.Should().BeTrue();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
    }

    [Fact]
    public void Should_DoNothing_When_ResumeIsCalledWithoutChannel()
    {
        var coordinator = new PlaybackCoordinator();
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;

        coordinator.ResumePlayback(PlaybackTarget.Inline);

        coordinator.IsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        coordinator.CurrentChannel.Should().BeNull();
        raised.Should().Be(0);
    }

    [Fact]
    public void Should_KeepChannelAndClearTarget_When_StopAllIsCalled()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Fullscreen, channel);

        coordinator.StopAll();

        coordinator.IsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
        coordinator.CurrentChannel.Should().Be(channel);
    }

    [Fact]
    public void Should_NotRaisePlaybackChanged_When_StopAllIsCalledWhileAlreadyStopped()
    {
        var coordinator = new PlaybackCoordinator();
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;

        coordinator.StopAll();

        raised.Should().Be(0);
    }

    [Fact]
    public void Should_ResumeOnAnotherTarget_When_ResumeIsCalledAfterStopAll()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Fullscreen, channel);
        coordinator.StopAll();

        coordinator.ResumePlayback(PlaybackTarget.Inline);

        coordinator.IsPlaying.Should().BeTrue();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
    }
}
