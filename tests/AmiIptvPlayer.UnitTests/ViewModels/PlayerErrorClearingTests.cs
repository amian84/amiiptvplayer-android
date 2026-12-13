using System.Windows.Input;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.ViewModels;

// Pauta 37: el mensaje de error de reproducción es en español y se
// limpia (al reproducir bien, al cambiar de vista y al cabo de unos
// segundos con un reloj testeable), nunca se queda fijo en pantalla.
public sealed class PlayerErrorClearingTests
{
    private static readonly Uri NewsUri = new("https://example.test/news-one.m3u8");
    private static readonly Uri SportUri = new("https://example.test/sport-one.m3u8");

    private readonly ManualTimeProvider _timeProvider = new();
    private readonly PlaybackCoordinator _coordinator = new();
    private readonly PlayerViewModel _player;

    public PlayerErrorClearingTests()
    {
        _player = new PlayerViewModel(_coordinator, NullLogger<PlayerViewModel>.Instance, _timeProvider);
    }

    [Fact]
    public void Should_ShowSpanishError_When_ReportPlaybackFailureIsCalled()
    {
        _player.ReportPlaybackFailure("Decoder init failed.");

        _player.HasError.Should().BeTrue();
        _player.ErrorMessage.Should().Be(PlayerViewModel.PlaybackErrorMessage);
        _player.ErrorMessage.Should().NotContain("could not be played");
    }

    [Fact]
    public void Should_ClearError_When_ReportPlaybackOpenedIsCalledAfterFailure()
    {
        _player.ReportPlaybackFailure("Decoder init failed.");

        _player.ReportPlaybackOpened();

        _player.HasError.Should().BeFalse();
        _player.ErrorMessage.Should().BeNull();
        _player.IsBusy.Should().BeFalse();
    }

    [Fact]
    public void Should_ClearError_When_ClearErrorIsCalled()
    {
        // Simula el cambio de vista (PlayerPage.OnDisappearing): el error
        // no se queda pegado para la próxima vez que se abra el
        // reproductor.
        _player.ReportPlaybackFailure("Decoder init failed.");

        _player.ClearError();

        _player.HasError.Should().BeFalse();
        _player.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void Should_ClearError_When_ErrorTimerFires()
    {
        _player.ReportPlaybackFailure("Decoder init failed.");

        _timeProvider.FireLatestTimer();

        _player.HasError.Should().BeFalse();
        _player.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void Should_KeepError_When_ErrorTimerHasNotFiredYet()
    {
        _player.ReportPlaybackFailure("Decoder init failed.");

        _player.ErrorMessage.Should().Be(PlayerViewModel.PlaybackErrorMessage);
        _player.HasError.Should().BeTrue();
    }

    [Fact]
    public void Should_KeepNewError_When_OldErrorTimerFires()
    {
        _player.ReportPlaybackFailure("First failure.");
        ManualTimeProvider.ManualTimer firstTimer = _timeProvider.LatestTimer;

        _player.ReportPlaybackFailure("Second failure.");

        firstTimer.Fire();

        _player.ErrorMessage.Should().Be(PlayerViewModel.PlaybackErrorMessage);
        _player.HasError.Should().BeTrue();
    }

    [Fact]
    public void Should_ClearError_When_LatestErrorTimerFiresAfterSecondFailure()
    {
        _player.ReportPlaybackFailure("First failure.");
        ManualTimeProvider.ManualTimer firstTimer = _timeProvider.LatestTimer;
        _player.ReportPlaybackFailure("Second failure.");

        firstTimer.Fire();
        _timeProvider.FireLatestTimer();

        _player.ErrorMessage.Should().BeNull();
        _player.HasError.Should().BeFalse();
    }

    // Limpiar también invalida el temporizador anterior: si su callback
    // ya estaba en vuelo y llega un error nuevo, el callback viejo no
    // debe limpiar el nuevo ni disponer su temporizador.
    [Fact]
    public void Should_KeepNewError_When_ClearedErrorTimerFiresAfterNewFailure()
    {
        _player.ReportPlaybackFailure("First failure.");
        ManualTimeProvider.ManualTimer firstTimer = _timeProvider.LatestTimer;
        _player.ClearError();
        _player.ReportPlaybackFailure("Second failure.");

        firstTimer.Fire();

        _player.ErrorMessage.Should().Be(PlayerViewModel.PlaybackErrorMessage);
        _player.HasError.Should().BeTrue();

        _timeProvider.FireLatestTimer();

        _player.ErrorMessage.Should().BeNull();
        _player.HasError.Should().BeFalse();
    }

    [Fact]
    public async Task Should_ClearSpanishError_When_NewChannelPlaysAfterFailure()
    {
        ChannelItemViewModel first = LiveChannel("News One", NewsUri);
        ChannelItemViewModel second = LiveChannel("Sport One", SportUri);
        await _player.PlayChannelAsync(first, TestContext.Current.CancellationToken);
        _player.ReportPlaybackFailure("Decoder init failed.");
        _player.ErrorMessage.Should().Be(PlayerViewModel.PlaybackErrorMessage);

        await _player.PlayChannelAsync(second, TestContext.Current.CancellationToken);

        _player.HasError.Should().BeFalse();
        _player.ErrorMessage.Should().BeNull();
        _player.CurrentChannel.Should().Be(second);
    }

    private static ChannelItemViewModel LiveChannel(string title, Uri uri) =>
        new(
            new Channel(1, title, uri, null, "General", DomainContentKind.Live, null, null),
            Substitute.For<ICommand>());

    // Reloj manual para los tests: el temporizador de limpieza del error
    // solo se dispara cuando el test lo pide, sin esperar en tiempo real.
    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly List<ManualTimer> _timers = [];

        public ManualTimer LatestTimer => _timers[^1];

        public override DateTimeOffset GetUtcNow() => new(2026, 12, 10, 18, 0, 0, TimeSpan.Zero);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state);
            _timers.Add(timer);
            return timer;
        }

        public void FireLatestTimer() => LatestTimer.Fire();

        public sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
        {
            public void Fire() => callback(state);

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
