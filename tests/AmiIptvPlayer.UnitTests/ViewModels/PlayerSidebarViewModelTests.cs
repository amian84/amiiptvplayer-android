using System.Windows.Input;
using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.ViewModels;

// Panel lateral del reproductor a pantalla completa (pauta 51):
// al abrirlo con un canal o una película sonando, la primera
// ventana de filas tiene que salir del catálogo. Sin estos tests
// la carga podía fallar en silencio y el panel quedaba vacío con
// solo el encabezado de grupo (prueba en el móvil de la PR #7).
public sealed class PlayerSidebarViewModelTests
{
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");

    [Fact]
    public async Task Should_ListChannels_When_SidebarOpensForLiveChannel()
    {
        ChannelsViewModel channels = await CreateChannelsAsync(
            TestCatalog.Entry(1, "La 2 HD 1080", new Uri("https://example.test/la2.m3u8"), null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "La 1 HD", new Uri("https://example.test/la1.m3u8"), null, "Spain", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(3, "Movie One", new Uri("https://example.test/movie.mp4"), null, "Movies", AmiIptvParser.ContentKind.Movie, null, null));
        var sidebar = new PlayerSidebarViewModel(
            channels,
            NullLogger<PlayerSidebarViewModel>.Instance);

        await sidebar.OpenForAsync(
            CurrentItem(1, "La 2 HD 1080", DomainContentKind.Live),
            TestContext.Current.CancellationToken);

        sidebar.IsBusy.Should().BeFalse();
        sidebar.GroupName.Should().Be(ChannelsViewModel.AllGroupsLabel);
        sidebar.Rows.Select(row => row.Label)
            .Should().ContainInOrder("La 2 HD 1080", "La 1 HD");
    }

    [Fact]
    public async Task Should_ListMovies_When_SidebarOpensForMovie()
    {
        ChannelsViewModel channels = await CreateChannelsAsync(
            TestCatalog.Entry(1, "Zorro", new Uri("https://example.test/zorro.mp4"), null, "Cine", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(2, "Águila", new Uri("https://example.test/aguila.mp4"), null, "Cine", AmiIptvParser.ContentKind.Movie, null, null),
            TestCatalog.Entry(3, "La 1 HD", new Uri("https://example.test/la1.m3u8"), null, "Spain", AmiIptvParser.ContentKind.Live, null, null));
        var sidebar = new PlayerSidebarViewModel(
            channels,
            NullLogger<PlayerSidebarViewModel>.Instance);

        await sidebar.OpenForAsync(
            CurrentItem(1, "Zorro", DomainContentKind.Movie),
            TestContext.Current.CancellationToken);

        sidebar.IsBusy.Should().BeFalse();
        sidebar.Rows.Select(row => row.Label)
            .Should().ContainInOrder("Águila", "Zorro");
    }

    private static ChannelItemViewModel CurrentItem(
        int number,
        string title,
        DomainContentKind kind)
    {
        ICommand command = new RelayCommand(() => { });
        return new ChannelItemViewModel(
            new Channel(
                number,
                title,
                new Uri("https://example.test/current.m3u8"),
                LogoUrl: null,
                Group: null,
                kind,
                TvgId: null,
                Duration: null),
            command);
    }

    private static async Task<ChannelsViewModel> CreateChannelsAsync(
        params PlaylistEntry[] entries)
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(
                Arg.Any<Uri>(),
                Arg.Any<string>(),
                Arg.Any<PlaylistCatalogOptions>(),
                Arg.Any<CancellationToken>(),
                Arg.Any<TimeSpan?>())
            .Returns(TestCatalog.Catalog(entries));
        IPlaylistStore playlistStore = Substitute.For<IPlaylistStore>();
        var saved = new SavedPlaylist("id", "Test", PlaylistUri, "Agent", 30, null);
        playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(saved);
        playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([saved]);
        IAppSettingsStore settings = Substitute.For<IAppSettingsStore>();
        settings.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        settings.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        var coordinator = new PlaybackCoordinator();
        var channels = new ChannelsViewModel(new ChannelsViewModelDependencies(
            new PlaylistService(
                loader,
                PlaylistOptions.Default,
                NullLogger<PlaylistService>.Instance),
            playlistStore,
            Substitute.For<IFavouriteStore>(),
            Substitute.For<IHistoryStore>(),
            new PlayerViewModel(coordinator, NullLogger<PlayerViewModel>.Instance),
            settings,
            NullLogger<ChannelsViewModel>.Instance,
            Substitute.For<IEpgService>(),
            Substitute.For<IEpgMatchStore>(),
            TimeProvider.System,
            Substitute.For<IEpgDiagnosticsStore>(),
            Substitute.For<IChannelVariantPicker>(),
            coordinator,
            NullLogService.Instance,
            NullPlaylistCacheStore.Instance));
        await channels.InitializeAsync(TestContext.Current.CancellationToken);
        return channels;
    }
}
