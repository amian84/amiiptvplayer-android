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

public sealed class MoviesAllViewModelTests
{
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u");
    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, null);

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IEpgService _epgService = Substitute.For<IEpgService>();
    private readonly IEpgMatchStore _epgMatchStore = Substitute.For<IEpgMatchStore>();
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
    private readonly IChannelVariantPicker _variantPicker = Substitute.For<IChannelVariantPicker>();

    private MoviesAllViewModel CreateViewModel(IPlaylistLoader? loader = null)
    {
        IPlaylistLoader effectiveLoader = loader ?? Substitute.For<IPlaylistLoader>();
        if (loader is null)
        {
            effectiveLoader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(TestCatalog.Catalog(TestCatalog.Entry(1, "Zorro", new Uri("https://example.test/zorro.mp4"), null, "Cine", AmiIptvParser.ContentKind.Movie, null, null),
                    TestCatalog.Entry(2, "Águila", new Uri("https://example.test/aguila.mp4"), null, "Cine", AmiIptvParser.ContentKind.Movie, null, null),
                    TestCatalog.Entry(3, "banana", new Uri("https://example.test/banana.mp4"), null, "Comedia", AmiIptvParser.ContentKind.Movie, null, null),
                    TestCatalog.Entry(4, "Casa", new Uri("https://example.test/casa.mp4"), null, "Comedia", AmiIptvParser.ContentKind.Movie, null, null),
                    TestCatalog.Entry(5, "News One", new Uri("https://example.test/news.m3u8"), null, "News", AmiIptvParser.ContentKind.Live, null, null)));
        }

        var service = new PlaylistService(effectiveLoader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        var playbackCoordinator = new PlaybackCoordinator();
        var player = new PlayerViewModel(playbackCoordinator, NullLogger<PlayerViewModel>.Instance);
        var channels = new ChannelsViewModel(new ChannelsViewModelDependencies(
            service,
            _playlistStore,
            _favouriteStore,
            _historyStore,
            player,
            _appSettingsStore,
            NullLogger<ChannelsViewModel>.Instance,
            _epgService,
            _epgMatchStore,
            TimeProvider.System,
            _epgDiagnosticsStore,
            _variantPicker,
            playbackCoordinator,
            NullLogService.Instance));
        return new MoviesAllViewModel(channels, NullLogger<MoviesAllViewModel>.Instance);
    }

    [Fact]
    public async Task Should_OrderMoviesAlphabetically_When_EnteringAllMovies()
    {
        MoviesAllViewModel viewModel = CreateViewModel();

        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        // En "Todas": orden alfabético sin distinguir mayúsculas ni
        // tildes; el canal en directo no es una película y queda fuera.
        viewModel.VisibleMovies.Select(item => item.Title)
            .Should().ContainInOrder("Águila", "banana", "Casa", "Zorro");
        viewModel.HasNoMovies.Should().BeFalse();
    }

    [Fact]
    public async Task Should_OrderMoviesAlphabetically_When_FilteredByGroup()
    {
        MoviesAllViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.SelectedMovieGroupName = "Comedia";
        await viewModel.WhenMovieFilterAppliedAsync();

        viewModel.VisibleMovies.Select(item => item.Title).Should().ContainInOrder("banana", "Casa");

        viewModel.SelectedMovieGroupName = "Cine";
        await viewModel.WhenMovieFilterAppliedAsync();

        viewModel.VisibleMovies.Select(item => item.Title).Should().ContainInOrder("Águila", "Zorro");
    }

    // Regresión del flake: cambiar de grupo dos veces seguidas sin
    // esperar entre medias lanzaba dos refiltros concurrentes que
    // aplicaban su resultado en cualquier orden sobre VisibleMovies.
    // Solo debe quedar aplicado el último grupo pedido.
    [Fact]
    public async Task Should_ApplyOnlyLastGroup_When_GroupChangesRapidly()
    {
        MoviesAllViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.SelectedMovieGroupName = "Comedia";
        viewModel.SelectedMovieGroupName = "Cine";
        viewModel.SearchText = "zorro";
        await viewModel.WhenMovieFilterAppliedAsync();

        viewModel.VisibleMovies.Select(item => item.Title).Should().ContainSingle(title => title == "Zorro");
        viewModel.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task Should_FilterByTitleWithinAllMovies_When_Searching()
    {
        MoviesAllViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.SearchText = "a";
        await viewModel.WhenMovieFilterAppliedAsync();

        // "a" casa con Águila, banana y Casa, sin distinguir mayúsculas
        // ni tildes; "Zorro" queda fuera. Orden alfabético.
        viewModel.VisibleMovies.Select(item => item.Title).Should().ContainInOrder("Águila", "banana", "Casa");
        viewModel.HasNoMovies.Should().BeFalse();
    }

    [Fact]
    public async Task Should_FilterByTitleWithinSelectedGroup_When_Searching()
    {
        MoviesAllViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.SelectedMovieGroupName = "Comedia";
        viewModel.SearchText = "banana";
        await viewModel.WhenMovieFilterAppliedAsync();

        viewModel.VisibleMovies.Select(item => item.Title).Should().ContainSingle(title => title == "banana");

        // La misma búsqueda en "Cine" no casa con ninguna película.
        viewModel.SelectedMovieGroupName = "Cine";
        await viewModel.WhenMovieFilterAppliedAsync();

        viewModel.VisibleMovies.Should().BeEmpty();
        viewModel.HasNoMovies.Should().BeTrue();
    }

    [Fact]
    public async Task Should_ShowNoMovies_When_SearchHasNoMatch()
    {
        MoviesAllViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.SearchText = "sin-coincidencias";
        await viewModel.WhenMovieFilterAppliedAsync();

        viewModel.VisibleMovies.Should().BeEmpty();
        viewModel.HasNoMovies.Should().BeTrue();
    }

    [Fact]
    public void Should_BuildMovieDetailRoute_When_MovieIsGiven()
    {
        var movie = new ChannelItemViewModel(
            new Channel(
                1,
                "Zorro",
                new Uri("https://example.test/zorro.mp4"),
                null,
                "Cine",
                DomainContentKind.Movie,
                null,
                null),
            Substitute.For<System.Windows.Input.ICommand>());

        MovieDetailViewModel.MovieDetailRoute(movie).Should().Be(
            "MovieDetailPage?movie=https%3A%2F%2Fexample.test%2Fzorro.mp4");
    }

    [Fact]
    public async Task Should_ListMovieGroupsWithTodosFirst_When_EnteringAllMovies()
    {
        MoviesAllViewModel viewModel = CreateViewModel();

        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        // Solo los grupos con películas, en el orden de la lista, con
        // "Todos" primero; el grupo de canales ("News") queda fuera.
        viewModel.MovieGroupNames.Should().ContainInOrder("Todos", "Cine", "Comedia");
        viewModel.SelectedMovieGroupName.Should().Be("Todos");
    }

    [Fact]
    public async Task Should_ShowFirstWindowAndLoadMore_When_MoreThanOneWindowOfMovies()
    {
        var entries = new List<PlaylistEntry>(85);
        for (int i = 1; i <= 85; i++)
        {
            entries.Add(TestCatalog.Entry(i, $"Película {i:00}", new Uri($"https://example.test/pelicula-{i:00}.mp4"), null, "Cine", AmiIptvParser.ContentKind.Movie, null, null));
        }

        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>())
            .Returns(TestCatalog.Catalog(entries.ToArray()));
        MoviesAllViewModel viewModel = CreateViewModel(loader);

        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleMovies.Should().HaveCount(ChannelsViewModel.WindowSize);
        viewModel.VisibleMovies[0].Title.Should().Be("Película 01");
        viewModel.VisibleMovies[39].Title.Should().Be("Película 40");

        await viewModel.LoadMoreMoviesCommand.ExecuteAsync(null);

        viewModel.VisibleMovies.Should().HaveCount(80);
        viewModel.VisibleMovies[79].Title.Should().Be("Película 80");

        await viewModel.LoadMoreMoviesCommand.ExecuteAsync(null);

        viewModel.VisibleMovies.Should().HaveCount(85);

        await viewModel.LoadMoreMoviesCommand.ExecuteAsync(null);

        viewModel.VisibleMovies.Should().HaveCount(85);
    }

    [Fact]
    public async Task Should_ShowSpinner_When_EnteringAllMovies()
    {
        MoviesAllViewModel viewModel = CreateViewModel();
        // Transiciones del spinner, sin carrera contra la continuación
        // de EnterAsync en otro hilo.
        var busyStates = new List<bool>();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.IsBusy))
            {
                busyStates.Add(viewModel.IsBusy);
            }
        };

        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        // El spinner estuvo activo durante la preparación, aunque la
        // lista ya esté cacheada, y se baja al terminar.
        busyStates.Should().Contain(true);
        viewModel.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task Should_ShowNoMovies_When_ListHasNoMovies()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(TestCatalog.Catalog(TestCatalog.Entry(1, "News One", new Uri("https://example.test/news.m3u8"), null, "News", AmiIptvParser.ContentKind.Live, null, null)));
        MoviesAllViewModel viewModel = CreateViewModel(loader);

        await viewModel.EnterAsync(TestContext.Current.CancellationToken);

        viewModel.VisibleMovies.Should().BeEmpty();
        viewModel.HasNoMovies.Should().BeTrue();
        viewModel.MovieGroupNames.Should().ContainSingle(group => group == "Todos");
    }

    [Fact]
    public async Task Should_ClearErrorMessage_When_RefilterSucceeds()
    {
        MoviesAllViewModel viewModel = CreateViewModel();
        await viewModel.EnterAsync(TestContext.Current.CancellationToken);
        viewModel.ErrorMessage = "Error anterior que ya no vale.";

        await viewModel.ApplyMovieFilterAsync(TestContext.Current.CancellationToken);

        viewModel.ErrorMessage.Should().BeNull();
        viewModel.VisibleMovies.Should().NotBeEmpty();
    }
}
