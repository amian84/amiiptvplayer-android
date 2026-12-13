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

// Pauta 37: un error de reproducción anterior no puede quedarse fijo en
// pantalla; al reproducir bien se limpia, y el mensaje es en español.
public sealed class ChannelsErrorClearingTests
{
    private static readonly Uri NewsUri = new("https://example.test/news-one.m3u8");
    private static readonly Uri SportUri = new("https://example.test/sport-one.m3u8");
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    // Catálogo nuevo por test (sin estado mutable compartido).
    private static PlaylistCatalog SampleCatalog() => TestCatalog.Catalog(TestCatalog.Entry(1, "News One", NewsUri, null, "News", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "Sport One", SportUri, null, "Sports", AmiIptvParser.ContentKind.Live, null, null));

    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, null);

    private static ChannelsViewModel CreateViewModel(IPlaybackCoordinator coordinator, PlayerViewModel player)
    {
        IPlaylistStore playlistStore = Substitute.For<IPlaylistStore>();
        IFavouriteStore favouriteStore = Substitute.For<IFavouriteStore>();
        IHistoryStore historyStore = Substitute.For<IHistoryStore>();
        IAppSettingsStore appSettingsStore = Substitute.For<IAppSettingsStore>();
        IEpgService epgService = Substitute.For<IEpgService>();
        IEpgMatchStore epgMatchStore = Substitute.For<IEpgMatchStore>();
        IEpgDiagnosticsStore epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
        IChannelVariantPicker variantPicker = Substitute.For<IChannelVariantPicker>();
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(SampleCatalog());
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        appSettingsStore.GetHideAdultContentAsync(Arg.Any<CancellationToken>()).Returns(false);
        return new ChannelsViewModel(new ChannelsViewModelDependencies(
            service,
            playlistStore,
            favouriteStore,
            historyStore,
            player,
            appSettingsStore,
            NullLogger<ChannelsViewModel>.Instance,
            epgService,
            epgMatchStore,
            TimeProvider.System,
            epgDiagnosticsStore,
            variantPicker,
            coordinator,
            NullLogService.Instance));
    }

    [Fact]
    public async Task Should_ClearErrorMessage_When_PlayInlineSucceeds()
    {
        var coordinator = new PlaybackCoordinator();
        var player = new PlayerViewModel(coordinator, NullLogger<PlayerViewModel>.Instance);
        ChannelsViewModel viewModel = CreateViewModel(coordinator, player);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];
        viewModel.ErrorMessage = "Error anterior que ya no vale.";

        viewModel.PlayInlineCommand.Execute(channel);

        viewModel.ErrorMessage.Should().BeNull();
        viewModel.InlineChannel.Should().Be(channel);
    }

    [Fact]
    public async Task Should_UseSpanishMessage_When_PlayInlineFails()
    {
        IPlaybackCoordinator coordinator = Substitute.For<IPlaybackCoordinator>();
        coordinator.When(c => c.Play(Arg.Any<PlaybackTarget>(), Arg.Any<ChannelItemViewModel>()))
            .Do(_ => throw new InvalidOperationException("No decoder"));
        var player = new PlayerViewModel(new PlaybackCoordinator(), NullLogger<PlayerViewModel>.Instance);
        ChannelsViewModel viewModel = CreateViewModel(coordinator, player);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        ChannelItemViewModel channel = viewModel.VisibleChannels[0];

        viewModel.PlayInlineCommand.Execute(channel);

        viewModel.ErrorMessage.Should().Be(PlayerViewModel.PlaybackErrorMessage);
        viewModel.ErrorMessage.Should().NotContain("could not be played");
    }
}
