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

public sealed class GuideViewModelTests
{
    private static readonly Uri NewsUri = new("https://example.test/news-one.m3u8");
    private static readonly Uri SportUri = new("https://example.test/sport-one.m3u8");


    private static readonly DateTimeOffset FixedNow = new(2026, 12, 13, 16, 30, 0, TimeSpan.Zero);

    private readonly PlaybackCoordinator _playbackCoordinator = new();
    private readonly PlayerViewModel _player;

    public GuideViewModelTests()
    {
        _player = new PlayerViewModel(_playbackCoordinator, NullLogger<PlayerViewModel>.Instance);
    }

    [Fact]
    public async Task Should_PlaySelectedProgramme_When_PlaySelectedIsInvokedOnLiveProgramme()
    {
        GuideViewModel viewModel = CreateViewModel();
        ChannelItemViewModel channel = LiveChannel("News One", NewsUri);
        viewModel.SelectedProgramme = LiveProgramme(channel);

        await viewModel.PlaySelectedCommand.ExecuteAsync(null);

        _player.CurrentChannel.Should().Be(channel);
    }

    [Fact]
    public async Task Should_PlaySecondProgramme_When_FirstPlayNavigationFails()
    {
        // El guard se libera en finally: si la navegación falla (en los
        // tests no hay Shell), el siguiente toque vuelve a reproducir.
        GuideViewModel viewModel = CreateViewModel();
        ChannelItemViewModel news = LiveChannel("News One", NewsUri);
        ChannelItemViewModel sport = LiveChannel("Sport One", SportUri);

        viewModel.SelectedProgramme = LiveProgramme(news);
        await viewModel.PlaySelectedCommand.ExecuteAsync(null);
        _player.CurrentChannel.Should().Be(news);

        viewModel.SelectedProgramme = LiveProgramme(sport);
        await viewModel.PlaySelectedCommand.ExecuteAsync(null);

        _player.CurrentChannel.Should().Be(sport);
    }

    // Pauta 75: la ficha distingue pasado de futuro; antes todo lo no
    // directo decía «aún no se está emitiendo».
    [Fact]
    public void Should_SayAlreadyAired_When_ProgrammeEnded()
    {
        DateTimeOffset now = new(2026, 12, 13, 16, 30, 0, TimeSpan.Zero);
        var programme = new EpgProgramme(
            "news.es", "News", now.AddMinutes(-61), now.AddMinutes(-1), null, null, null);

        GuideViewModel.ProgrammeStatusText(programme, now)
            .Should().Be("Este programa ya se emitió.");
    }

    [Fact]
    public void Should_SayNotYetAiring_When_ProgrammeIsFuture()
    {
        DateTimeOffset now = new(2026, 12, 13, 16, 30, 0, TimeSpan.Zero);
        var programme = new EpgProgramme(
            "news.es", "News", now.AddHours(1), now.AddHours(2), null, null, null);

        GuideViewModel.ProgrammeStatusText(programme, now)
            .Should().Be("Este programa aún no se está emitiendo.");
    }

    [Fact]
    public void Should_SayAiringNow_When_ProgrammeIsLive()
    {
        DateTimeOffset now = new(2026, 12, 13, 16, 30, 0, TimeSpan.Zero);
        var programme = new EpgProgramme(
            "news.es", "News", now.AddMinutes(-30), now.AddMinutes(30), null, null, null);

        GuideViewModel.ProgrammeStatusText(programme, now)
            .Should().Be("Se está emitiendo ahora.");
    }

    private GuideViewModel CreateViewModel()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(
            TestCatalog.Catalog());
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        var channels = new ChannelsViewModel(new ChannelsViewModelDependencies(
            service,
            Substitute.For<IPlaylistStore>(),
            Substitute.For<IFavouriteStore>(),
            Substitute.For<IHistoryStore>(),
            _player,
            Substitute.For<IAppSettingsStore>(),
            NullLogger<ChannelsViewModel>.Instance,
            Substitute.For<IEpgService>(),
            Substitute.For<IEpgMatchStore>(),
            new FakeTimeProvider(FixedNow),
            Substitute.For<IEpgDiagnosticsStore>(),
            Substitute.For<IChannelVariantPicker>(),
            _playbackCoordinator,
            NullLogService.Instance));
        return new GuideViewModel(
            channels,
            Substitute.For<IEpgService>(),
            _player,
            new FakeTimeProvider(FixedNow),
            NullLogger<GuideViewModel>.Instance);
    }

    private static ChannelItemViewModel LiveChannel(string title, Uri uri) =>
        new(
            new Channel(1, title, uri, null, "News", DomainContentKind.Live, null, null),
            Substitute.For<ICommand>());

    private static GuideProgrammeItem LiveProgramme(ChannelItemViewModel channel)
    {
        DateTimeOffset now = FixedNow;
        return new GuideProgrammeItem(
            channel,
            new EpgProgramme("news.es", "News", now.AddHours(-1), now.AddHours(1), null, null, null),
            100,
            true,
            Substitute.For<ICommand>());
    }
}
