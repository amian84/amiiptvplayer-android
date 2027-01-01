using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Configuration;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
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

    private static readonly PlaylistCatalog SampleParsed = TestCatalog.Catalog(TestCatalog.Entry(1, "News One", ChannelUri, null, "News", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "Sport One", new Uri("https://example.test/sport-one.m3u8"), null, "Sports", AmiIptvParser.ContentKind.Live, null, null));

    private static readonly SavedPlaylist Saved = new("id", "Test", PlaylistUri, "Agent", 30, null);

    private static readonly Uri OtherPlaylistUri = new("https://example.com/other.m3u");

    private static readonly SavedPlaylist OtherSaved = new("other-id", "Other", OtherPlaylistUri, "Agent", 30, null);

    private static readonly PlaylistCatalog OtherParsed = TestCatalog.Catalog(TestCatalog.Entry(1, "Other One", new Uri("https://example.test/other-one.m3u8"), null, "Other", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(2, "Other Two", new Uri("https://example.test/other-two.m3u8"), null, "Other", AmiIptvParser.ContentKind.Live, null, null),
            TestCatalog.Entry(3, "Other Three", new Uri("https://example.test/other-three.m3u8"), null, "Other", AmiIptvParser.ContentKind.Live, null, null));

    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly IFavouriteStore _favouriteStore = Substitute.For<IFavouriteStore>();
    private readonly IHistoryStore _historyStore = Substitute.For<IHistoryStore>();
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IEpgService _epgService = Substitute.For<IEpgService>();
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore = Substitute.For<IEpgDiagnosticsStore>();
    private readonly ILogService _logService = Substitute.For<ILogService>();
    private readonly INotificationService _notificationService = Substitute.For<INotificationService>();
    private readonly IExportedConfigurationFileStore _exportedConfigurationFile = Substitute.For<IExportedConfigurationFileStore>();
    private readonly IPlayerSettingsStore _playerSettingsStore = Substitute.For<IPlayerSettingsStore>();

    private SettingsViewModel CreateViewModel(ChannelsViewModel? channelsViewModel = null, IPlaylistCacheStore? cacheStore = null, bool withConfigurationTransfer = false)
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(SampleParsed);
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([ChannelUri]);
        _historyStore.GetRecentAsync(Arg.Any<CancellationToken>()).Returns([ChannelUri, new Uri("https://example.test/other.m3u8")]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(false);
        _appSettingsStore.GetEpgSourceModeAsync(Arg.Any<CancellationToken>()).Returns(EpgSourceMode.Default);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        _appSettingsStore.GetPlaylistRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(5);
        _appSettingsStore.GetRefreshPlaylistOnStartupAsync(Arg.Any<CancellationToken>()).Returns(false);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetTmdbApiKeyAsync(Arg.Any<CancellationToken>()).Returns((string?)null);
        _appSettingsStore.GetDebugLoggingEnabledAsync(Arg.Any<CancellationToken>()).Returns(false);
        _playerSettingsStore.GetSeekIntervalSecondsAsync(Arg.Any<CancellationToken>()).Returns(10);
        _epgService.GetLastUpdatedAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns((DateTimeOffset?)null);
        return new SettingsViewModel(new SettingsViewModelDependencies(
            service,
            _playlistStore,
            _favouriteStore,
            _historyStore,
            _appSettingsStore,
            NullLogger<SettingsViewModel>.Instance,
            "1.0.0",
            _epgService,
            _epgDiagnosticsStore,
            _logService,
            channelsViewModel,
            cacheStore,
            _notificationService,
            withConfigurationTransfer
                ? new ConfigurationTransferService(
                    _playlistStore,
                    _favouriteStore,
                    _historyStore,
                    _appSettingsStore,
                    Substitute.For<IThemeStore>(),
                    new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero)))
                : null,
            null,
            _exportedConfigurationFile,
            _playerSettingsStore));
    }

    private ChannelsViewModel CreateChannelsViewModel(IPlaylistLoader? playlistLoader = null)
    {
        IPlaylistLoader loader = playlistLoader ?? Substitute.For<IPlaylistLoader>();
        if (playlistLoader is null)
        {
            loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>()).Returns(SampleParsed);
        }
        var service = new PlaylistService(loader, PlaylistOptions.Default, NullLogger<PlaylistService>.Instance);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(Saved);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved]);
        _favouriteStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([ChannelUri]);
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(false);
        _appSettingsStore.GetEpgSourceModeAsync(Arg.Any<CancellationToken>()).Returns(EpgSourceMode.Default);
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        _appSettingsStore.GetPlaylistRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(5);
        _appSettingsStore.GetRefreshPlaylistOnStartupAsync(Arg.Any<CancellationToken>()).Returns(false);
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(true);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(true);
        var playbackCoordinator = new PlaybackCoordinator();
        var player = new PlayerViewModel(playbackCoordinator, NullLogger<PlayerViewModel>.Instance);
        return new ChannelsViewModel(new ChannelsViewModelDependencies(
            service,
            _playlistStore,
            _favouriteStore,
            _historyStore,
            player,
            _appSettingsStore,
            NullLogger<ChannelsViewModel>.Instance,
            _epgService,
            Substitute.For<IEpgMatchStore>(),
            new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero)),
            _epgDiagnosticsStore,
            Substitute.For<IChannelVariantPicker>(),
            playbackCoordinator,
            NullLogService.Instance,
            null,
            _notificationService));
    }

    [Fact]
    public async Task Should_ShowSpinner_When_SettingsAreLoaded()
    {
        SettingsViewModel viewModel = CreateViewModel();
        // La carga se retiene en la primera lectura para que la
        // comprobación del spinner no dependa de quién gane la carrera
        // entre el hilo del test y la continuación tras Task.Yield().
        var settingsTcs = new TaskCompletionSource<bool>();
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(Arg.Any<CancellationToken>()).Returns(settingsTcs.Task);

        Task loading = viewModel.LoadCommand.ExecuteAsync(null);

        // El spinner está activo durante la carga, aunque Ajustes sea
        // una vista ligera, y se baja al terminar sin quedarse en true.
        viewModel.IsBusy.Should().BeTrue();
        settingsTcs.SetResult(false);
        await loading;
        viewModel.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task Should_DeleteExportedConfigurationFile_When_SettingsAreLoaded()
    {
        SettingsViewModel viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        // El JSON exportado lleva credenciales: al abrir Ajustes se
        // borra el que quede en caché de una exportación anterior
        // (decisión de David del 2026-12-16, OQ-2).
        await _exportedConfigurationFile.Received(1).DeleteAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_LoadSettingsWithoutError_When_DeletingExportedConfigurationFileFails()
    {
        _exportedConfigurationFile
            .DeleteAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("Cache file is locked.")));
        SettingsViewModel viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.StatusMessage.Should().BeNull();
        viewModel.SavedPlaylistCount.Should().Be(1);
    }

    [Fact]
    public async Task Should_NotDeleteExportedConfigurationFile_When_ReloadingSettingsInSameVisitAfterExporting()
    {
        _exportedConfigurationFile.FilePath.Returns("/cache/amiptvplayer-configuracion.json");
        SettingsViewModel viewModel = CreateViewModel(withConfigurationTransfer: true);
        string? sharedPath = null;
        viewModel.ShareConfigurationFileAsync = path =>
        {
            sharedPath = path;
            return Task.CompletedTask;
        };
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.ExportConfigurationCommand.ExecuteAsync(null);
        await viewModel.LoadCommand.ExecuteAsync(null);

        // Exportado en esta visita: recargar Ajustes no lo borra,
        // porque la app destino del Share puede no haberlo leído
        // aún. Solo se borró al entrar, antes de exportar.
        sharedPath.Should().Be("/cache/amiptvplayer-configuracion.json");
        await _exportedConfigurationFile.Received(1).DeleteAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_DeleteExportedConfigurationFile_When_EnteringSettingsAgainAfterExporting()
    {
        _exportedConfigurationFile.FilePath.Returns("/cache/amiptvplayer-configuracion.json");
        SettingsViewModel viewModel = CreateViewModel(withConfigurationTransfer: true);
        viewModel.ShareConfigurationFileAsync = _ => Task.CompletedTask;
        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.ExportConfigurationCommand.ExecuteAsync(null);

        // Salir de Ajustes termina la visita: la próxima entrada sí
        // borra el fichero exportado que quede en caché.
        viewModel.DetachFromChannels();
        await viewModel.LoadCommand.ExecuteAsync(null);

        await _exportedConfigurationFile.Received(2).DeleteAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_DeleteExportedConfigurationFile_When_SavingExportFails()
    {
        _exportedConfigurationFile.FilePath.Returns("/cache/amiptvplayer-configuracion.json");
        _exportedConfigurationFile
            .SaveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("Cache is full.")));
        SettingsViewModel viewModel = CreateViewModel(withConfigurationTransfer: true);
        viewModel.ShareConfigurationFileAsync = _ => Task.CompletedTask;

        await viewModel.ExportConfigurationCommand.ExecuteAsync(null);
        await viewModel.LoadCommand.ExecuteAsync(null);

        // Si guardar falla a mitad, el parcial con credenciales no
        // queda protegido: la siguiente carga lo borra.
        viewModel.ConfigurationStatusMessage.Should().Be("No se pudo exportar la configuración.");
        await _exportedConfigurationFile.Received(1).DeleteAsync(Arg.Any<CancellationToken>());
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
    public void Should_Be24Hours_When_DefaultRefreshIntervalIsRead() =>
        IAppSettingsStore.DefaultEpgRefreshIntervalHours.Should().Be(24);

    // Pauta 53: el intervalo de actualización de la lista es 5 h por
    // defecto y «refrescar al arrancar» va desactivado.
    [Fact]
    public void Should_Be5Hours_When_DefaultPlaylistRefreshIntervalIsRead() =>
        IAppSettingsStore.DefaultPlaylistRefreshIntervalHours.Should().Be(5);

    [Fact]
    public void Should_BeDisabled_When_DefaultRefreshPlaylistOnStartupIsRead() =>
        IAppSettingsStore.DefaultRefreshPlaylistOnStartup.Should().BeFalse();

    // Doble toque en el vídeo (decisión de David del
    // 2027-01-01): intervalo 10 s por defecto, opciones
    // 10/20/30/60, se carga y se guarda al cambiarlo.
    [Fact]
    public async Task Should_LoadAndSaveSeekInterval_When_SettingsAreLoadedAndChanged()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _playerSettingsStore.GetSeekIntervalSecondsAsync(Arg.Any<CancellationToken>()).Returns(30);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SeekIntervalSeconds.Should().Be(30);
        viewModel.SeekIntervalOptions.Should().Equal(10, 20, 30, 60);

        viewModel.SeekIntervalSeconds = 60;

        for (int i = 0; i < 100; i++)
        {
            try
            {
                await _playerSettingsStore.Received(1).SaveSeekIntervalSecondsAsync(60, Arg.Any<CancellationToken>());
                return;
            }
            catch (NSubstitute.Exceptions.ReceivedCallsException)
            {
                await Task.Yield();
            }
        }

        throw new InvalidOperationException("No se guardó el intervalo del doble toque.");
    }

    [Fact]
    public void Should_NormalizeSeekIntervalToDefault_When_ValueIsNotAnOption()
    {
        IPlayerSettingsStore.DefaultSeekIntervalSeconds.Should().Be(10);
        IPlayerSettingsStore.NormalizeSeekInterval(45).Should().Be(10);
        IPlayerSettingsStore.NormalizeSeekInterval(20).Should().Be(20);
    }

    [Fact]
    public async Task Should_LoadPlaylistRefreshSettings_When_SettingsAreLoaded()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _appSettingsStore.GetPlaylistRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(12);
        _appSettingsStore.GetRefreshPlaylistOnStartupAsync(Arg.Any<CancellationToken>()).Returns(true);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.PlaylistRefreshIntervalHours.Should().Be(12);
        viewModel.RefreshPlaylistOnStartup.Should().BeTrue();
        viewModel.PlaylistRefreshIntervalOptions.Should().Contain(5);
    }

    [Fact]
    public async Task Should_SavePlaylistRefreshInterval_When_IntervalChanges()
    {
        SettingsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.PlaylistRefreshIntervalHours = 12;

        for (int i = 0; i < 100; i++)
        {
            try
            {
                await _appSettingsStore.Received(1).SavePlaylistRefreshIntervalHoursAsync(12, Arg.Any<CancellationToken>());
                return;
            }
            catch (NSubstitute.Exceptions.ReceivedCallsException)
            {
                await Task.Yield();
            }
        }

        await _appSettingsStore.Received(1).SavePlaylistRefreshIntervalHoursAsync(12, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_SaveRefreshPlaylistOnStartup_When_ToggleChanges()
    {
        SettingsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.RefreshPlaylistOnStartup = true;

        for (int i = 0; i < 100; i++)
        {
            try
            {
                await _appSettingsStore.Received(1).SaveRefreshPlaylistOnStartupAsync(true, Arg.Any<CancellationToken>());
                return;
            }
            catch (NSubstitute.Exceptions.ReceivedCallsException)
            {
                await Task.Yield();
            }
        }

        await _appSettingsStore.Received(1).SaveRefreshPlaylistOnStartupAsync(true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ShowPlaylistStatus_When_RefreshPlaylistIsUnavailable()
    {
        SettingsViewModel viewModel = CreateViewModel();

        await viewModel.RefreshPlaylistCommand.ExecuteAsync(null);

        viewModel.PlaylistStatusMessage.Should().Be("La lista no se pudo refrescar.");
    }

    [Fact]
    public async Task Should_RefreshPlaylist_When_RefreshPlaylistCommandIsExecuted()
    {
        ChannelsViewModel channels = CreateChannelsViewModel();
        await channels.InitializeAsync(TestContext.Current.CancellationToken);
        SettingsViewModel viewModel = CreateViewModel(channels);

        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.ChannelCount.Should().Be(2);

        await viewModel.RefreshPlaylistCommand.ExecuteAsync(null);
        await viewModel.WhenPlaylistRefreshCompletedAsync();

        viewModel.PlaylistStatusMessage.Should().Be("Lista actualizada.");
        viewModel.ChannelCount.Should().Be(2);
    }

    // Pauta 73: refrescar la lista ya no bloquea la UI con spinner;
    // va por debajo y al terminar queda apuntado en
    // «Notificaciones» (inicio y éxito).
    [Fact]
    public async Task Should_NotBlockUi_When_PlaylistIsRefreshed()
    {
        // La descarga del refresco queda retenida tras una puerta:
        // sin ella puede terminar antes de comprobar el mensaje
        // intermedio y el test falla por carrera (CI #17).
        var refreshGate = new TaskCompletionSource<PlaylistCatalog>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        bool holdRefresh = false;
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>())
            .Returns(_ => holdRefresh ? refreshGate.Task : Task.FromResult(SampleParsed));
        ChannelsViewModel channels = CreateChannelsViewModel(loader);
        await channels.InitializeAsync(TestContext.Current.CancellationToken);
        await channels.WhenEpgEnrichedAsync();
        SettingsViewModel viewModel = CreateViewModel(channels);
        await viewModel.LoadCommand.ExecuteAsync(null);
        _notificationService.ClearReceivedCalls();
        holdRefresh = true;

        await viewModel.RefreshPlaylistCommand.ExecuteAsync(null);

        viewModel.IsBusy.Should().BeFalse();
        viewModel.PlaylistStatusMessage.Should().Be("Actualizando la lista en segundo plano…");
        refreshGate.SetResult(SampleParsed);
        await viewModel.WhenPlaylistRefreshCompletedAsync();
        viewModel.PlaylistStatusMessage.Should().Be("Lista actualizada.");
        _notificationService.Received(1).Notify(
            NotificationLevel.Info,
            Arg.Is<string>(message => message.Contains("Iniciando la actualización de la lista")));
        _notificationService.Received(1).Notify(
            NotificationLevel.Success,
            Arg.Is<string>(message => message.Contains("finalizada con éxito")));
    }

    // Pauta 66: al cambiar de lista activa y recargarse su contenido,
    // el contador de canales de Ajustes se refresca solo, sin salir y
    // volver a entrar en la página.
    [Fact]
    public async Task Should_RefreshChannelCount_When_ActivePlaylistChanges()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>())
            .Returns(call => call.Arg<Uri>() == OtherPlaylistUri ? OtherParsed : SampleParsed);
        ChannelsViewModel channels = CreateChannelsViewModel(loader);
        await channels.InitializeAsync(TestContext.Current.CancellationToken);
        SettingsViewModel viewModel = CreateViewModel(channels);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.ChannelCount.Should().Be(2);

        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(OtherSaved);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([Saved, OtherSaved]);
        await channels.ReloadAsync(TestContext.Current.CancellationToken);

        // El refresco de contadores va en segundo plano: se espera a
        // que aplique sin dormir el hilo.
        for (int i = 0; i < 100 && viewModel.ChannelCount != 3; i++)
        {
            await Task.Yield();
        }

        viewModel.ChannelCount.Should().Be(3);
        viewModel.SavedPlaylistCount.Should().Be(2);
    }

    // Pauta 66: si la lista en memoria sigue siendo la anterior (la
    // recarga de la nueva aún no terminó o falló, p. ej. HTTP 429),
    // el contador cuenta la copia local de la activa, nunca el número
    // de la lista anterior.
    [Fact]
    public async Task Should_CountCachedCopy_When_LoadedPlaylistIsThePreviousOne()
    {
        ChannelsViewModel channels = CreateChannelsViewModel();
        await channels.InitializeAsync(TestContext.Current.CancellationToken);
        IPlaylistCacheStore cacheStore = Substitute.For<IPlaylistCacheStore>();
        cacheStore.GetEntryCountAsync(OtherPlaylistUri, Arg.Any<CancellationToken>()).Returns(5);
        SettingsViewModel viewModel = CreateViewModel(channels, cacheStore);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(OtherSaved);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.ChannelCount.Should().Be(5);
    }

    // Pauta 66: al desaparecer Ajustes se desuscribe de los cambios de
    // la lista cargada (ViewModel transitorio sobre un singleton) y al
    // volver a cargar se resuscribe y cuenta la lista activa.
    [Fact]
    public async Task Should_NotRefreshCounts_When_DetachedFromChannels()
    {
        IPlaylistLoader loader = Substitute.For<IPlaylistLoader>();
        loader.LoadAsync(Arg.Any<Uri>(), Arg.Any<string>(), Arg.Any<PlaylistCatalogOptions>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>())
            .Returns(call => call.Arg<Uri>() == OtherPlaylistUri ? OtherParsed : SampleParsed);
        ChannelsViewModel channels = CreateChannelsViewModel(loader);
        await channels.InitializeAsync(TestContext.Current.CancellationToken);
        SettingsViewModel viewModel = CreateViewModel(channels);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.ChannelCount.Should().Be(2);

        viewModel.DetachFromChannels();
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(OtherSaved);
        await channels.ReloadAsync(TestContext.Current.CancellationToken);
        for (int i = 0; i < 20; i++)
        {
            await Task.Yield();
        }

        viewModel.ChannelCount.Should().Be(2);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.ChannelCount.Should().Be(3);
    }

    [Fact]
    public async Task Should_LoadRefreshInterval_When_SettingsAreLoaded()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(48);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.EpgRefreshIntervalHours.Should().Be(48);
    }

    [Fact]
    public async Task Should_LoadDefaultRefreshInterval_When_StoreReturnsDefault()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>())
            .Returns(IAppSettingsStore.DefaultEpgRefreshIntervalHours);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.EpgRefreshIntervalHours.Should().Be(24);
    }

    [Fact]
    public async Task Should_SaveRefreshInterval_When_IntervalChanges()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _appSettingsStore.GetEpgRefreshIntervalHoursAsync(Arg.Any<CancellationToken>()).Returns(24);
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.EpgRefreshIntervalHours = 48;

        for (int i = 0; i < 100; i++)
        {
            try
            {
                await _appSettingsStore.Received(1).SaveEpgRefreshIntervalHoursAsync(48, Arg.Any<CancellationToken>());
                return;
            }
            catch (NSubstitute.Exceptions.ReceivedCallsException)
            {
                await Task.Yield();
            }
        }

        await _appSettingsStore.Received(1).SaveEpgRefreshIntervalHoursAsync(48, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_SetStatusMessage_When_LoadThrows()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<SavedPlaylist>>(new InvalidOperationException("boom")));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.StatusMessage.Should().Be("No se pudieron cargar los ajustes.");
    }

    // OQ-4 de la PR #4 (decisión de David del 2026-12-15): la tarjeta
    // de «Acerca de» en Ajustes queda limpia, solo logo, nombre y la
    // versión que expone el ViewModel.
    [Fact]
    public void Should_ExposeAppVersion_When_ViewModelIsCreated()
    {
        SettingsViewModel viewModel = CreateViewModel();

        viewModel.AppVersion.Should().Be("1.0.0");
    }

    // Pauta 72: en Ajustes ya no se edita la configuración de EPG
    // (vive en «Mis listas»); la sección muestra la lista activa, el
    // estado de su guía y avisa en español si su fuente por defecto
    // no está disponible, apuntando a «Mis listas».
    [Fact]
    public async Task Should_ShowActivePlaylistAndWarning_When_SettingsAreLoaded()
    {
        SettingsViewModel viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.HasActivePlaylist.Should().BeTrue();
        viewModel.EpgPlaylistName.Should().Be("Lista activa: Test");
        viewModel.EpgStatusMessage.Should().Contain("EPG por defecto no disponible");
        viewModel.EpgStatusMessage.Should().Contain("no trae usuario y contraseña de Xtream");
        viewModel.EpgStatusMessage.Should().Contain("«Mis listas»");
        viewModel.EpgLastUpdated.Should().Be("EPG no cargada.");
    }

    [Fact]
    public async Task Should_NotWarnAboutDefaultEpg_When_ActivePlaylistIsXtream()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(new SavedPlaylist(
            "xtream",
            "Xtream",
            new Uri("http://servidor.example.test:8080/get.php?username=usuario&password=clave"),
            "Agent",
            30,
            null));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.EpgStatusMessage.Should().BeNull();
    }

    // Pauta 72: con la activa en custom con URL (configurada en
    // «Mis listas») no hay aviso de disponibilidad en Ajustes.
    [Fact]
    public async Task Should_NotWarnAboutEpg_When_ActivePlaylistModeIsCustomWithUrl()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(
            Saved with { EpgMode = EpgSourceMode.Custom, EpgCustomUrl = "https://example.test/epg.xml" });

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.EpgPlaylistName.Should().Be("Lista activa: Test");
        viewModel.EpgStatusMessage.Should().BeNull();
    }

    // Pauta 72: con la activa en custom sin URL, Ajustes avisa y
    // apunta a «Mis listas» para escribirla editando la lista.
    [Fact]
    public async Task Should_WarnAboutMissingCustomUrl_When_ActivePlaylistModeIsCustomWithoutUrl()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(
            Saved with { EpgMode = EpgSourceMode.Custom, EpgCustomUrl = null });

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.EpgStatusMessage.Should().Contain("EPG custom no configurada");
        viewModel.EpgStatusMessage.Should().Contain("«Mis listas»");
    }

    [Fact]
    public async Task Should_RefreshGuide_When_RefreshIsInvoked()
    {
        SettingsViewModel viewModel = CreateViewModel();
        var guide = new EpgGuide(new Dictionary<string, IReadOnlyList<EpgProgramme>>(), new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero));
        _epgService.RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(Result.Success<EpgGuide>(guide));
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.RefreshEpgCommand.ExecuteAsync(null);
        await viewModel.WhenEpgRefreshCompletedAsync();

        await _epgService.Received(1).RefreshAsync(
            Arg.Is<SavedPlaylist>(playlist => playlist.Id == Saved.Id),
            Arg.Any<CancellationToken>());
        viewModel.EpgStatusMessage.Should().Be("EPG actualizada.");
    }

    // Pautas 69 y 72: sin lista activa la sección de EPG lo dice, el
    // refresco no descarga nada y no se guarda ninguna configuración.
    [Fact]
    public async Task Should_ShowNoActivePlaylist_When_ThereIsNoActivePlaylist()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns((SavedPlaylist?)null);
        _playlistStore.GetAllAsync(Arg.Any<CancellationToken>()).Returns([]);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.HasActivePlaylist.Should().BeFalse();
        viewModel.EpgPlaylistName.Should().Be("Sin lista activa");
        viewModel.EpgStatusMessage.Should().Contain("no hay lista activa");

        await viewModel.RefreshEpgCommand.ExecuteAsync(null);

        viewModel.EpgStatusMessage.Should().Contain("no hay lista activa");
        viewModel.EpgLastUpdated.Should().Be("EPG no cargada.");
        await _epgService.DidNotReceive().RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
        await _playlistStore.DidNotReceive().SaveAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ShowNoDiagnosticsMessage_When_ShareIsRequestedWithoutReport()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _epgDiagnosticsStore.ExistsAsync(Arg.Any<CancellationToken>()).Returns(false);

        await viewModel.ShareEpgDiagnosticsCommand.ExecuteAsync(null);

        viewModel.EpgStatusMessage.Should().Be("Aún no hay registro de la EPG.");
    }

    [Fact]
    public async Task Should_LoadDisplaySettings_When_SettingsAreLoaded()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _appSettingsStore.GetHideSeparatorsAsync(Arg.Any<CancellationToken>()).Returns(false);
        _appSettingsStore.GetGroupChannelsAsync(Arg.Any<CancellationToken>()).Returns(false);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.HideSeparators.Should().BeFalse();
        viewModel.GroupChannels.Should().BeFalse();
    }

    [Fact]
    public async Task Should_LoadDisplaySettingsDefaults_When_StoreReturnsDefaults()
    {
        SettingsViewModel viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.HideSeparators.Should().BeTrue();
        viewModel.GroupChannels.Should().BeTrue();
    }

    [Fact]
    public async Task Should_SaveHideSeparators_When_HideSeparatorsChanges()
    {
        SettingsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.HideSeparators = false;

        for (int i = 0; i < 100; i++)
        {
            try
            {
                await _appSettingsStore.Received(1).SaveHideSeparatorsAsync(false, Arg.Any<CancellationToken>());
                return;
            }
            catch (NSubstitute.Exceptions.ReceivedCallsException)
            {
                await Task.Yield();
            }
        }

        await _appSettingsStore.Received(1).SaveHideSeparatorsAsync(false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_SaveGroupChannels_When_GroupChannelsChanges()
    {
        SettingsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.GroupChannels = false;

        for (int i = 0; i < 100; i++)
        {
            try
            {
                await _appSettingsStore.Received(1).SaveGroupChannelsAsync(false, Arg.Any<CancellationToken>());
                return;
            }
            catch (NSubstitute.Exceptions.ReceivedCallsException)
            {
                await Task.Yield();
            }
        }

        await _appSettingsStore.Received(1).SaveGroupChannelsAsync(false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_LoadTmdbApiKey_When_SettingsAreLoaded()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _appSettingsStore.GetTmdbApiKeyAsync(Arg.Any<CancellationToken>()).Returns("tmdb-key-123");

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.TmdbApiKey.Should().Be("tmdb-key-123");
    }

    [Fact]
    public async Task Should_LoadEmptyTmdbApiKey_When_StoreReturnsNull()
    {
        SettingsViewModel viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.TmdbApiKey.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_SaveTmdbApiKey_When_SaveTmdbApiKeyIsInvoked()
    {
        SettingsViewModel viewModel = CreateViewModel();
        viewModel.TmdbApiKey = "tmdb-key-123";

        await viewModel.SaveTmdbApiKeyCommand.ExecuteAsync(null);

        await _appSettingsStore.Received(1).SaveTmdbApiKeyAsync("tmdb-key-123", Arg.Any<CancellationToken>());
        viewModel.TmdbStatusMessage.Should().Be("Clave de TMDB guardada.");
    }

    [Fact]
    public async Task Should_ClearTmdbApiKey_When_SaveTmdbApiKeyIsInvokedWithEmptyKey()
    {
        SettingsViewModel viewModel = CreateViewModel();
        viewModel.TmdbApiKey = "   ";

        await viewModel.SaveTmdbApiKeyCommand.ExecuteAsync(null);

        await _appSettingsStore.Received(1).SaveTmdbApiKeyAsync(null, Arg.Any<CancellationToken>());
        viewModel.TmdbStatusMessage.Should().Be("Clave de TMDB borrada.");
    }

    // Pauta 73: refrescar la EPG ya no bloquea la UI con spinner; va
    // por debajo, el estado lo dice, y al terminar se actualiza solo
    // y queda apuntado en «Notificaciones» (inicio y éxito).
    [Fact]
    public async Task Should_NotBlockUi_When_EpgIsRefreshed()
    {
        SettingsViewModel viewModel = CreateViewModel();
        var guide = new EpgGuide(new Dictionary<string, IReadOnlyList<EpgProgramme>>(), new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero));
        // El refresco se retiene hasta que el test lo libera, para
        // comprobar que la UI no queda bloqueada mientras descarga.
        var refreshTcs = new TaskCompletionSource<Result<EpgGuide>>();
        _epgService.RefreshAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>()).Returns(refreshTcs.Task);
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.RefreshEpgCommand.ExecuteAsync(null);

        viewModel.IsBusy.Should().BeFalse();
        viewModel.EpgStatusMessage.Should().Be("Actualizando la EPG en segundo plano…");
        _notificationService.Received(1).Notify(
            NotificationLevel.Info,
            Arg.Is<string>(message => message.Contains("Iniciando la actualización de la EPG")));
        refreshTcs.SetResult(Result.Success<EpgGuide>(guide));
        await viewModel.WhenEpgRefreshCompletedAsync();
        viewModel.IsBusy.Should().BeFalse();
        viewModel.EpgStatusMessage.Should().Be("EPG actualizada.");
        _notificationService.Received(1).Notify(
            NotificationLevel.Success,
            Arg.Is<string>(message => message.Contains("finalizada con éxito")));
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

    [Fact]
    public async Task Should_NotClearHistory_When_ConfirmationIsDeclined()
    {
        SettingsViewModel viewModel = CreateViewModel();
        viewModel.ConfirmDeleteAsync = (_, _) => Task.FromResult(false);
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.ClearHistoryCommand.ExecuteAsync(null);

        await _historyStore.DidNotReceive().ClearAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_LoadDebugLogging_When_SettingsAreLoaded()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _appSettingsStore.GetDebugLoggingEnabledAsync(Arg.Any<CancellationToken>()).Returns(true);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.DebugLoggingEnabled.Should().BeTrue();
        _logService.Received(1).SetEnabled(true);
    }

    [Fact]
    public async Task Should_LoadDebugLoggingDisabled_When_StoreReturnsDefault()
    {
        SettingsViewModel viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.DebugLoggingEnabled.Should().BeFalse();
        _logService.Received(1).SetEnabled(false);
    }

    [Fact]
    public async Task Should_SaveDebugLogging_When_DebugLoggingChanges()
    {
        SettingsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.DebugLoggingEnabled = true;

        _logService.Received(1).SetEnabled(true);
        for (int i = 0; i < 100; i++)
        {
            try
            {
                await _appSettingsStore.Received(1).SaveDebugLoggingEnabledAsync(true, Arg.Any<CancellationToken>());
                return;
            }
            catch (NSubstitute.Exceptions.ReceivedCallsException)
            {
                await Task.Yield();
            }
        }

        await _appSettingsStore.Received(1).SaveDebugLoggingEnabledAsync(true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ShowNoDebugLogMessage_When_ShareIsRequestedWithoutLog()
    {
        SettingsViewModel viewModel = CreateViewModel();
        _logService.ExistsAsync(Arg.Any<CancellationToken>()).Returns(false);

        await viewModel.ShareDebugLogCommand.ExecuteAsync(null);

        viewModel.DebugLogStatusMessage.Should().Be("Aún no hay registro de depuración.");
    }

    // Dos refrescos de contadores solapados: el viejo, retenido
    // esperando la última actualización de la EPG, no pisa la sección
    // EPG que ya aplicó el nuevo al terminar después.
    [Fact]
    public async Task Should_NotApplyStaleEpgSection_When_CountsRefreshOverlaps()
    {
        ChannelsViewModel channels = CreateChannelsViewModel();
        SettingsViewModel viewModel = CreateViewModel(channels);
        var staleGate = new TaskCompletionSource<DateTimeOffset?>(TaskCreationOptions.RunContinuationsAsynchronously);
        DateTimeOffset freshUpdated = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
        _epgService.GetLastUpdatedAsync(Arg.Any<SavedPlaylist>(), Arg.Any<CancellationToken>())
            .Returns(staleGate.Task, Task.FromResult<DateTimeOffset?>(freshUpdated));

        channels.ActivePlaylistId = Saved.Id;
        for (int i = 0; i < 100 && !_epgService.ReceivedCalls().Any(); i++)
        {
            await Task.Yield();
        }

        channels.ChannelCount = 2;
        for (int i = 0; i < 100 && viewModel.EpgLastUpdated is null; i++)
        {
            await Task.Yield();
        }

        viewModel.EpgLastUpdated.Should().Be($"EPG actualizada: {freshUpdated:dd/MM/yyyy HH:mm}.");

        staleGate.SetResult(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        for (int i = 0; i < 20; i++)
        {
            await Task.Yield();
        }

        viewModel.EpgLastUpdated.Should().Be($"EPG actualizada: {freshUpdated:dd/MM/yyyy HH:mm}.");
    }
}
