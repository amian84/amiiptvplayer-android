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

public sealed class SettingsViewModelTests
{
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");
    private static readonly Uri ChannelUri = new("https://example.test/news-one.m3u8");

    private static readonly ParsedPlaylist SampleParsed = new(
        [
            new ParsedPlaylistEntry(1, "News One", ChannelUri, null, "News", DomainContentKind.Live, null, null),
            new ParsedPlaylistEntry(2, "Sport One", new Uri("https://example.test/sport-one.m3u8"), null, "Sports", DomainContentKind.Live, null, null),
        ],
        ["News", "Sports"],
        null);

    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, true, null);

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();

    private SettingsViewModel CreateViewModel()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(SampleParsed);
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([ChannelUri]);
        _historyStore.GetRecentAsync(Arg.Any<CancellationToken>()).Returns([ChannelUri, new Uri("https://example.test/other.m3u8")]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(false);
        return new SettingsViewModel(new SettingsViewModelDependencies(
            service,
            _playlistStore,
            _favouriteStore,
            _historyStore,
            _appSettingsStore,
            NullLogger<SettingsViewModel>.Instance,
            "1.0.0"));
    }

    [Fact]
    public async Task Should_LoadCounts_When_SettingsAreLoaded()
    {
        SettingsViewModel viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.ChannelCount.Should().Be(2);
        viewModel.FavouriteCount.Should().Be(1);
        viewModel.HistoryCount.Should().Be(2);
        viewModel.SavedPlaylistCount.Should().Be(1);
        viewModel.ResetFiltersOnTabChange.Should().BeFalse();
        viewModel.AppVersion.Should().Be("1.0.0");
    }

    [Fact]
    public async Task Should_SetStatusMessage_When_LoadThrows()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<SavedPlaylist>>(new InvalidOperationException("boom")));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.StatusMessage.Should().Be("The settings could not be loaded.");
    }

    [Fact]
    public async Task Should_ClearHistory_When_ClearHistoryIsInvoked()
    {
        SettingsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.ClearHistoryCommand.ExecuteAsync(null);

        viewModel.HistoryCount.Should().Be(0);
        viewModel.StatusMessage.Should().Be("Historial borrado.");
        await _historyStore.Received(1).ClearAsync(Arg.Any<CancellationToken>());
    }
}
