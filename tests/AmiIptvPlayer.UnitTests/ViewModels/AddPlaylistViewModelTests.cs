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

public sealed class AddPlaylistViewModelTests
{
    private static readonly Uri FirstUri = new("https://example.com/first.m3u");
    private static readonly Uri SecondUri = new("https://example.com/second.m3u");
    private static readonly Uri FirstChannelUri = new("https://example.test/first-one.m3u8");
    private static readonly Uri SecondChannelUri = new("https://example.test/second-one.m3u8");

    private static readonly PlaylistCatalog FirstParsed = TestCatalog.Catalog(TestCatalog.Entry(1, "First One", FirstChannelUri, null, "News", AmiIptvParser.ContentKind.Live, null, null));

    private static readonly PlaylistCatalog SecondParsed = TestCatalog.Catalog(TestCatalog.Entry(1, "Second One", SecondChannelUri, null, "Sports", AmiIptvParser.ContentKind.Live, null, null));

    private static readonly SavedPlaylist First = new("first-id", "First", FirstUri, "Agent", 30, null);
    private static readonly SavedPlaylist Second = new("second-id", "Second", SecondUri, "Agent", 30, null);

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IEpgService _epgService = Substitute.For<IEpgService>();
    private readonly IEpgMatchStore _epgMatchStore = Substitute.For<IEpgMatchStore>();
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
    private readonly IChannelVariantPicker _variantPicker = Substitute.For<IChannelVariantPicker>();
    private readonly IPlaylistCacheStore _cacheStore = Substitute.For<IPlaylistCacheStore>();
    private readonly IEpgGuideStore _epgGuideStore = Substitute.For<IEpgGuideStore>();
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly AddPlaylistViewModel _viewModel;
    private readonly IPlaylistLoader _loader;

    public AddPlaylistViewModelTests()
    {
        _loader = Substitute.For<IPlaylistLoader>();
        _loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Uri>() == SecondUri ? SecondParsed : FirstParsed);
        var service = new PlaylistService(_loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([First, Second]);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(First);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        var playbackCoordinator = new PlaybackCoordinator();
        var player = new PlayerViewModel(playbackCoordinator, NullLogger<PlayerViewModel>.Instance);
        _channelsViewModel = new ChannelsViewModel(new ChannelsViewModelDependencies(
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
        _viewModel = new AddPlaylistViewModel(
            service,
            _playlistStore,
            _channelsViewModel,
            NullLogger<AddPlaylistViewModel>.Instance,
            playlistCacheStore: _cacheStore,
            epgGuideStore: _epgGuideStore,
            epgMatchStore: _epgMatchStore);
    }

    [Fact]
    public async Task Should_MarkActivePlaylist_When_SavedPlaylistsAreLoaded()
    {
        await _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null);

        _viewModel.SavedPlaylists.Should().HaveCount(2);
        _viewModel.SavedPlaylists[0].IsActive.Should().BeTrue();
        _viewModel.SavedPlaylists[0].IsNotActive.Should().BeFalse();
        _viewModel.SavedPlaylists[1].IsActive.Should().BeFalse();
        _viewModel.SavedPlaylists[1].IsNotActive.Should().BeTrue();
    }

    [Fact]
    public async Task Should_MarkSecondPlaylistAsActive_When_SecondPlaylistIsActive()
    {
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Second);

        await _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null);

        _viewModel.SavedPlaylists[0].IsActive.Should().BeFalse();
        _viewModel.SavedPlaylists[1].IsActive.Should().BeTrue();
        _viewModel.SavedPlaylists[1].IsNotActive.Should().BeFalse();
    }

    [Fact]
    public async Task Should_ReloadChannelsAndChangeActiveMark_When_AnotherPlaylistIsActivated()
    {
        await _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null);
        await _channelsViewModel.InitializeAsync(TestContext.Current.CancellationToken);
        _channelsViewModel.VisibleChannels.Should().ContainSingle().Which.Title.Should().Be("First One");
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Second);

        await _viewModel.SetActiveCommand.ExecuteAsync(Second);

        await _playlistStore.Received(1).SetActiveAsync("second-id", Arg.Any<CancellationToken>());
        _viewModel.SavedPlaylists[0].IsActive.Should().BeFalse();
        _viewModel.SavedPlaylists[1].IsActive.Should().BeTrue();
        _channelsViewModel.VisibleChannels.Should().ContainSingle().Which.Title.Should().Be("Second One");
        _viewModel.StatusMessage.Should().Be("Lista activa: Second.");
    }

    [Fact]
    public async Task Should_ShowSpinner_When_SavedPlaylistsAreLoaded()
    {
        // La carga se retiene en la primera lectura para que la
        // comprobación del spinner no dependa de quién gane la carrera
        // entre el hilo del test y la continuación tras Task.Yield().
        var loadTcs = new TaskCompletionSource<IReadOnlyList<SavedPlaylist>>();
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns(loadTcs.Task);

        Task loading = _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null);

        // Cargar las listas deja la UI no responsiva: el spinner está
        // activo durante la carga y se baja al terminar.
        _viewModel.IsBusy.Should().BeTrue();
        loadTcs.SetResult([First, Second]);
        await loading;
        _viewModel.IsBusy.Should().BeFalse();
        _viewModel.SavedPlaylists.Should().HaveCount(2);
    }

    [Fact]
    public async Task Should_ShowSpinner_When_AnotherPlaylistIsActivated()
    {
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Second);
        // La activación se retiene hasta que el test la libera, para
        // que la comprobación del spinner no dependa de una carrera.
        var activateTcs = new TaskCompletionSource();
        _playlistStore.SetActiveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(activateTcs.Task);

        Task activating = _viewModel.SetActiveCommand.ExecuteAsync(Second);

        // Activar otra lista la recarga: el spinner está activo durante
        // el refresco y se baja al terminar.
        _viewModel.IsBusy.Should().BeTrue();
        activateTcs.SetResult();
        await activating;
        _viewModel.IsBusy.Should().BeFalse();
    }

    // Pauta 63: el botón de la lista activa dice «Activa» y va
    // deshabilitado (IsNotActive false); el de las demás, «Activar».
    [Fact]
    public async Task Should_ShowActivaDisabledAndActivarEnabled_When_SavedPlaylistsAreLoaded()
    {
        await _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null);

        _viewModel.SavedPlaylists[0].ActivateButtonText.Should().Be("Activa");
        _viewModel.SavedPlaylists[0].IsNotActive.Should().BeFalse();
        _viewModel.SavedPlaylists[1].ActivateButtonText.Should().Be("Activar");
        _viewModel.SavedPlaylists[1].IsNotActive.Should().BeTrue();
    }

    // Pauta 65: editar rellena el formulario con los datos guardados.
    [Fact]
    public void Should_FillFormWithSavedData_When_EditingAPlaylist()
    {
        _viewModel.EditCommand.Execute(Second);

        _viewModel.IsEditing.Should().BeTrue();
        _viewModel.FormTitle.Should().Be("Editar lista");
        _viewModel.SaveButtonText.Should().Be("Guardar cambios");
        _viewModel.PlaylistName.Should().Be("Second");
        _viewModel.PlaylistUrl.Should().Be(SecondUri.ToString());
        _viewModel.UserAgent.Should().Be("Agent");
        _viewModel.TimeoutSeconds.Should().Be(30);
    }

    // Pauta 65: guardar la edición de la lista activa conserva su Id,
    // guarda los cambios y recarga su contenido.
    [Fact]
    public async Task Should_SaveWithSameIdAndReloadChannels_When_EditingTheActivePlaylist()
    {
        await _channelsViewModel.InitializeAsync(TestContext.Current.CancellationToken);
        _viewModel.EditCommand.Execute(First);
        _viewModel.PlaylistName = "First renombrada";
        _viewModel.UserAgent = "OtroAgent";

        await _viewModel.SaveAndLoadCommand.ExecuteAsync(null);

        await _playlistStore.Received(1).SaveAsync(
            Arg.Is<SavedPlaylist>(saved =>
                saved.Id == "first-id"
                && saved.Name == "First renombrada"
                && saved.Url == FirstUri
                && saved.UserAgent == "OtroAgent"),
            Arg.Any<CancellationToken>());
        // Descargas: carga inicial, validación de la edición y recarga
        // del contenido de la lista activa editada.
        await _loader.Received(3).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
        _channelsViewModel.VisibleChannels.Should().ContainSingle().Which.Title.Should().Be("First One");
        _viewModel.IsEditing.Should().BeFalse();
        _viewModel.StatusMessage.Should().Be("Lista actualizada: First renombrada.");
    }

    // Pauta 65: guardar la edición de una lista que no es la activa no
    // recarga los canales ni cambia la activa.
    [Fact]
    public async Task Should_SaveWithoutReloadingChannels_When_EditingANonActivePlaylist()
    {
        await _channelsViewModel.InitializeAsync(TestContext.Current.CancellationToken);
        _viewModel.EditCommand.Execute(Second);
        _viewModel.PlaylistName = "Second renombrada";

        await _viewModel.SaveAndLoadCommand.ExecuteAsync(null);

        await _playlistStore.Received(1).SaveAsync(
            Arg.Is<SavedPlaylist>(saved => saved.Id == "second-id" && saved.Name == "Second renombrada"),
            Arg.Any<CancellationToken>());
        await _playlistStore.DidNotReceive().SetActiveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        // Descargas: carga inicial y validación de la edición, sin recarga.
        await _loader.Received(2).LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>());
        _channelsViewModel.VisibleChannels.Should().ContainSingle().Which.Title.Should().Be("First One");
        _viewModel.IsEditing.Should().BeFalse();
    }

    // Pauta 65: cancelar la edición limpia el formulario y vuelve al
    // modo añadir sin guardar nada.
    [Fact]
    public async Task Should_ResetForm_When_EditIsCancelled()
    {
        _viewModel.EditCommand.Execute(Second);

        _viewModel.CancelEditCommand.Execute(null);

        _viewModel.IsEditing.Should().BeFalse();
        _viewModel.FormTitle.Should().Be("Añadir lista");
        _viewModel.PlaylistUrl.Should().BeEmpty();
        _viewModel.PlaylistName.Should().BeEmpty();
        await _playlistStore.DidNotReceive().SaveAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
    }

    // Pauta 67: borrar una lista guardada borra también su copia
    // local, para no dejarla huérfana en disco.
    [Fact]
    public async Task Should_DeleteLocalCopy_When_PlaylistIsDeleted()
    {
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Second]);

        await _viewModel.DeleteCommand.ExecuteAsync(First);

        await _playlistStore.Received(1).DeleteAsync("first-id", Arg.Any<CancellationToken>());
        await _cacheStore.Received(1).DeleteAsync(FirstUri, Arg.Any<CancellationToken>());
    }

    // Pauta 67: si otra lista guardada comparte la misma URL, su copia
    // local se conserva al borrar la primera.
    [Fact]
    public async Task Should_KeepLocalCopy_When_AnotherPlaylistSharesTheUrl()
    {
        var sameUrl = new SavedPlaylist("copy-id", "Copy", FirstUri, "Agent", 30, null);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([sameUrl, Second]);

        await _viewModel.DeleteCommand.ExecuteAsync(First);

        await _cacheStore.DidNotReceive().DeleteAsync(Arg.Any<Uri>(), Arg.Any<CancellationToken>());
    }

    // Pauta 67: guardar una lista deja la descarga de validación como
    // su copia local, para entrar con ella sin descargar otra vez.
    [Fact]
    public async Task Should_SaveLocalCopy_When_PlaylistIsEdited()
    {
        _viewModel.EditCommand.Execute(Second);

        await _viewModel.SaveAndLoadCommand.ExecuteAsync(null);

        await _cacheStore.Received(1).SaveAsync(
            SecondUri,
            Arg.Is<PlaylistCatalog>(catalog => catalog.EntryCount == 1),
            Arg.Any<CancellationToken>());
        await _cacheStore.DidNotReceive().DeleteAsync(Arg.Any<Uri>(), Arg.Any<CancellationToken>());
    }

    // Pauta 67: si la edición cambia la URL, la copia de la URL
    // antigua se borra y la nueva queda guardada.
    [Fact]
    public async Task Should_DeleteOldLocalCopy_When_EditedPlaylistUrlChanges()
    {
        _viewModel.EditCommand.Execute(Second);
        _viewModel.PlaylistUrl = "https://example.com/second-new.m3u";

        await _viewModel.SaveAndLoadCommand.ExecuteAsync(null);

        await _cacheStore.Received(1).SaveAsync(
            new Uri("https://example.com/second-new.m3u"),
            Arg.Any<PlaylistCatalog>(),
            Arg.Any<CancellationToken>());
        await _cacheStore.Received(1).DeleteAsync(SecondUri, Arg.Any<CancellationToken>());
    }

    // Pauta 69: editar una lista conserva su configuración de EPG.
    [Fact]
    public async Task Should_KeepEpgConfiguration_When_PlaylistIsEdited()
    {
        SavedPlaylist custom = Second with
        {
            EpgMode = EpgSourceMode.Custom,
            EpgCustomUrl = "https://example.test/epg.xml",
        };
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([First, custom]);
        _viewModel.EditCommand.Execute(custom);
        _viewModel.PlaylistName = "Second renombrada";

        await _viewModel.SaveAndLoadCommand.ExecuteAsync(null);

        await _playlistStore.Received(1).SaveAsync(
            Arg.Is<SavedPlaylist>(saved =>
                saved.Id == "second-id"
                && saved.EpgMode == EpgSourceMode.Custom
                && saved.EpgCustomUrl == "https://example.test/epg.xml"),
            Arg.Any<CancellationToken>());
    }

    // Pauta 69: una lista nueva nace con la EPG por defecto. (La
    // navegación a Canales falla en tests, sin Shell, y queda recogida
    // en el ViewModel; el guardado ya ocurrió antes.)
    [Fact]
    public async Task Should_SaveNewPlaylistWithDefaultEpg_When_PlaylistIsAdded()
    {
        _viewModel.PlaylistUrl = "https://example.com/nueva.m3u";
        _viewModel.PlaylistName = "Nueva";

        await _viewModel.SaveAndLoadCommand.ExecuteAsync(null);

        await _playlistStore.Received(1).SaveAsync(
            Arg.Is<SavedPlaylist>(saved =>
                saved.Name == "Nueva"
                && saved.EpgMode == EpgSourceMode.Default
                && saved.EpgCustomUrl == null),
            Arg.Any<CancellationToken>());
    }

    // Pauta 69: borrar una lista borra también su guía EPG y su
    // matching, sin dejarlos huérfanos.
    [Fact]
    public async Task Should_DeleteEpgGuideAndMatches_When_PlaylistIsDeleted()
    {
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Second]);

        await _viewModel.DeleteCommand.ExecuteAsync(First);

        await _epgGuideStore.Received(1).DeleteAsync("first-id", Arg.Any<CancellationToken>());
        await _epgMatchStore.Received(1).DeleteAsync("first-id", Arg.Any<CancellationToken>());
    }
}
