using AmiIptvPlayer.App.Views.Controls;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Views;

// Doble toque en el vídeo (decisión de David del 2027-01-01):
// el toque simple espera la ventana del doble para no
// enseñar/ocultar el OSD cuando se quería avanzar/retroceder.
public sealed class VideoTapHandlerTests
{
    private readonly FakeTimeProvider _timeProvider =
        new(new DateTimeOffset(2027, 1, 1, 17, 30, 0, TimeSpan.Zero));

    private readonly TaskCompletionSource _delayCompletion = new();

    private VideoTapHandler CreateHandler(List<string> actions) =>
        new(
            () => actions.Add("simple"),
            isRightSide =>
            {
                actions.Add(isRightSide ? "doble-derecha" : "doble-izquierda");
                return Task.CompletedTask;
            },
            NullLogger.Instance,
            _timeProvider,
            (_, cancellationToken) =>
                _delayCompletion.Task.WaitAsync(cancellationToken));

    [Fact]
    public async Task Should_RunSingleTapAfterWindow_When_TappedOnce()
    {
        var actions = new List<string>();
        VideoTapHandler handler = CreateHandler(actions);

        handler.OnTap(isRightSide: true);
        actions.Should().BeEmpty();

        _timeProvider.Advance(VideoTapHandler.DoubleTapWindow);
        _delayCompletion.TrySetResult();
        await Task.Yield();

        actions.Should().Equal("simple");
    }

    [Fact]
    public async Task Should_RunDoubleTapAndCancelSingle_When_TappedTwiceOnSameSide()
    {
        var actions = new List<string>();
        VideoTapHandler handler = CreateHandler(actions);

        handler.OnTap(isRightSide: false);
        handler.OnTap(isRightSide: false);
        _timeProvider.Advance(VideoTapHandler.DoubleTapWindow);
        _delayCompletion.TrySetResult();
        await Task.Yield();

        actions.Should().Equal("doble-izquierda");
    }

    [Fact]
    public async Task Should_RunTwoSingleTaps_When_TappedOnOppositeSides()
    {
        var actions = new List<string>();
        VideoTapHandler handler = CreateHandler(actions);

        handler.OnTap(isRightSide: true);
        handler.OnTap(isRightSide: false);
        _timeProvider.Advance(VideoTapHandler.DoubleTapWindow);
        _delayCompletion.TrySetResult();
        await Task.Yield();

        actions.Should().Equal("simple", "simple");
    }
}
