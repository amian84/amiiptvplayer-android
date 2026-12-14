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

    // Reanudar hacia None dejaría IsPlaying true sin reproductor
    // activo: misma guarda que Play.
    [Fact]
    public void Should_Throw_When_ResumeIsCalledWithNoneTarget()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Inline, channel);
        coordinator.Pause(PlaybackTarget.Inline);

        Action resume = () => coordinator.ResumePlayback(PlaybackTarget.None);

        resume.Should().Throw<ArgumentOutOfRangeException>();
        coordinator.IsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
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

    // Pauta 23 (singleton): reproducir en Canales (pantalla completa) y
    // luego en Inicio (en línea) deja un solo objetivo activo y un solo
    // canal sonando, con un cambio por cada Play y ningún objetivo extra.
    [Fact]
    public void Should_KeepOnlyOneActiveTarget_When_PlayMovesFromFullscreenToInline()
    {
        var coordinator = new PlaybackCoordinator();
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;
        ChannelItemViewModel fullscreen = ChannelItem("News One", "https://example.test/news-one.m3u8");
        ChannelItemViewModel inline = ChannelItem("Sport One", "https://example.test/sport-one.m3u8");
        coordinator.Play(PlaybackTarget.Fullscreen, fullscreen);

        coordinator.Play(PlaybackTarget.Inline, inline);

        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(inline);
        coordinator.IsPlaying.Should().BeTrue();
        raised.Should().Be(2);
    }

    // Pauta 23: un segundo Play del mismo canal en el mismo reproductor
    // (p. ej. doble toque) no emite otro cambio: no reinicia el stream
    // ni deja dos reproducciones.
    [Fact]
    public void Should_NotRaisePlaybackChanged_When_PlayIsCalledAgainForSameChannelAndTarget()
    {
        var coordinator = new PlaybackCoordinator();
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Inline, channel);

        coordinator.Play(PlaybackTarget.Inline, channel);

        raised.Should().Be(1);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
        coordinator.IsPlaying.Should().BeTrue();
    }

    // El mismo canal en otro reproductor sí cambia: es el cambio de
    // Canales a Inicio (o al revés) y solo queda activo el nuevo.
    [Fact]
    public void Should_RaisePlaybackChanged_When_PlayIsCalledAgainForSameChannelOnAnotherTarget()
    {
        var coordinator = new PlaybackCoordinator();
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Inline, channel);

        coordinator.Play(PlaybackTarget.Fullscreen, channel);

        raised.Should().Be(2);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Fullscreen);
        coordinator.CurrentChannel.Should().Be(channel);
        coordinator.IsPlaying.Should().BeTrue();
    }

    // Pauta 23: navegar fuera y volver no duplica la reproducción: si el
    // canal ya está sonando en ese reproductor, reanudar no emite otro
    // cambio (el Play del elemento no se repite).
    [Fact]
    public void Should_NotRaisePlaybackChanged_When_ResumeIsCalledWhileAlreadyPlayingOnSameTarget()
    {
        var coordinator = new PlaybackCoordinator();
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Inline, channel);

        coordinator.ResumePlayback(PlaybackTarget.Inline);

        raised.Should().Be(1);
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
        coordinator.IsPlaying.Should().BeTrue();
    }

    // Pauta 55: la pausa de los controles nativos del PlayerView actúa
    // sobre el ExoPlayer sin pasar por el coordinador; al reportarla,
    // el estado único pasa a pausa y conserva canal y reproductor.
    [Fact]
    public void Should_Pause_When_NativeControlsPauseTheActiveTarget()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Inline, channel);

        coordinator.ReportNativePlaybackState(PlaybackTarget.Inline, playWhenReady: false);

        coordinator.IsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
    }

    // Pauta 55: el play de los controles nativos tras la pausa nativa
    // reanuda el mismo canal en el mismo reproductor, una sola vez.
    [Fact]
    public void Should_ResumeSameChannel_When_NativeControlsPlayAfterNativePause()
    {
        var coordinator = new PlaybackCoordinator();
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Inline, channel);
        coordinator.ReportNativePlaybackState(PlaybackTarget.Inline, playWhenReady: false);

        coordinator.ReportNativePlaybackState(PlaybackTarget.Inline, playWhenReady: true);

        raised.Should().Be(3);
        coordinator.IsPlaying.Should().BeTrue();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Inline);
        coordinator.CurrentChannel.Should().Be(channel);
    }

    // Pauta 55: un play nativo en el reproductor que no es el activo
    // (p. ej. una vista duplicada) no roba la reproducción ni deja dos
    // sonando: el activo sigue siendo el de pantalla completa.
    [Fact]
    public void Should_IgnoreNativePlay_When_AnotherTargetIsActive()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Fullscreen, channel);

        coordinator.ReportNativePlaybackState(PlaybackTarget.Inline, playWhenReady: true);

        coordinator.IsPlaying.Should().BeTrue();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Fullscreen);
    }

    // Pauta 55: la pausa impuesta a un reproductor duplicado no pausa
    // al que sí suena.
    [Fact]
    public void Should_IgnoreNativePause_When_AnotherTargetIsActive()
    {
        var coordinator = new PlaybackCoordinator();
        ChannelItemViewModel channel = ChannelItem("News One", "https://example.test/news-one.m3u8");
        coordinator.Play(PlaybackTarget.Fullscreen, channel);

        coordinator.ReportNativePlaybackState(PlaybackTarget.Inline, playWhenReady: false);

        coordinator.IsPlaying.Should().BeTrue();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.Fullscreen);
    }

    // Pauta 55: sin canal no hay nada que sincronizar.
    [Fact]
    public void Should_DoNothing_When_NativeStateIsReportedWithoutChannel()
    {
        var coordinator = new PlaybackCoordinator();
        int raised = 0;
        coordinator.PlaybackChanged += (_, _) => raised++;

        coordinator.ReportNativePlaybackState(PlaybackTarget.Inline, playWhenReady: true);
        coordinator.ReportNativePlaybackState(PlaybackTarget.Inline, playWhenReady: false);

        raised.Should().Be(0);
        coordinator.IsPlaying.Should().BeFalse();
        coordinator.ActiveTarget.Should().Be(PlaybackTarget.None);
    }
}
