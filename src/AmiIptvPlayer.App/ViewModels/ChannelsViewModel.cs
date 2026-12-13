using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;
using LibraryContentKind = AmiIptvParser.ContentKind;

namespace AmiIptvPlayer.App.ViewModels;

// Lista activa sobre el motor común de AmiIptvParser 1.1.0: la lista
// vive en un PlaylistCatalog (carga por URL o desde el JSON local,
// agrupación de repetidos, separadores, filtro de adultos, series y
// consultas por ventana son de la librería) y la app solo crea
// ChannelItemViewModel para la ventana que se ve más la siguiente
// (pauta 70: 20 + 20 al entrar, 40 más al hacer scroll), nunca uno
// por canal de la lista entera. Cuándo refrescar lo decide la app
// (copia local primero, actualización caducada o pedida en segundo
// plano), la EPG es la de la lista activa (pauta 69) y se enriquece en
// segundo plano tras entrar.
public sealed partial class ChannelsViewModel : ObservableObject
{
    private readonly PlaylistService _playlistService;
    private readonly IPlaylistStore _playlistStore;
    private readonly IFavouriteStore _favouriteStore;
    private readonly IHistoryStore _historyStore;
    private readonly PlayerViewModel _playerViewModel;
    private readonly IAppSettingsStore _appSettingsStore;
    private readonly ILogger<ChannelsViewModel> _logger;
    private readonly IEpgService _epgService;
    private readonly IEpgMatchStore _epgMatchStore;
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore;
    private readonly IChannelVariantPicker _variantPicker;
    private readonly IPlaybackCoordinator _playbackCoordinator;
    private readonly ILogService _logService;
    private readonly IPlaylistCacheStore _playlistCacheStore;
    private readonly INotificationService _notificationService;
    private readonly TimeProvider _timeProvider;
    private bool _initialized;

    // Catálogo de la lista activa y su variante sin agrupar (carruseles
    // y «Ver todo» de Cine muestran cada película suelta, como hasta
    // ahora; la agrupación de Ajustes manda en Canales, Ahora TV,
    // Favoritos y Guía). La variante sin agrupar se construye solo si
    // hace falta y se invalida al cambiar de lista o de ajustes.
    private PlaylistCatalog? _catalog;
    private PlaylistCatalog? _ungroupedCatalog;
    private PlaylistCatalog? _ungroupedSource;
    private SavedPlaylist? _activePlaylist;
    private HashSet<string> _favouriteUrls = new(StringComparer.Ordinal);

    // Guía EPG de la lista activa ya resuelta en esta sesión y su
    // matching persistido (canal -> canal EPG por URL de stream), con
    // la fecha y la fuente para las que se calculó. Los items que se
    // crean después de resolver la guía nacen ya con su programa; los
    // creados antes se actualizan al terminar el enriquecimiento.
    private EpgGuide? _epgGuide;
    private bool _epgResolved;
    private string? _epgAppliedPlaylistId;
    private Dictionary<string, string>? _epgMatches;

    // El matching vale para una guía con los mismos ids de canal y la
    // misma fuente (pauta 71), no para una fecha concreta: redescargar
    // la misma guía no lo invalida.
    private string? _epgMatchesChannelIdsHash;
    private string? _epgMatchesSourceHash;

    // Ajustes de visualización (Ajustes): ocultar separadores y agrupar
    // canales repetidos, ambos activados por defecto, y ocultar el
    // contenido para adultos, DESACTIVADO por defecto (pauta 40). Se
    // pasan a la librería como PlaylistCatalogOptions.
    private bool _hideSeparators = true;
    private bool _groupChannels = true;
    private bool _hideAdultContent;

    // Ventana visible: cuántos elementos tiene el filtro completo y
    // desde dónde sigue la siguiente ventana al hacer scroll. Solo
    // existen los ChannelItemViewModel ya creados (pauta 70).
    private int _visibleTotal;
    private int _nextSkip;
    private bool _loadingMore;

    // Firma del último filtro aplicado: ApplyFilter no reconstruye la
    // ventana si nada ha cambiado desde la última aplicación.
    private FilterSignature? _lastAppliedSignature;
    private int _channelsVersion;
    private int _favouritesVersion;

    // Mientras está activo, los cambios de propiedad no aplican el
    // filtro: ResetFilter aplica una sola vez al final.
    private bool _suppressFilterApply;

    // Spinner con contador (pauta 59): varias operaciones pueden estar
    // en curso a la vez y el overlay solo se baja cuando termina la
    // última.
    private int _busyCount;

    // Refiltro asíncrono (pauta 59): secuencia del último refiltro
    // lanzado y su tarea; solo aplica el último cambio.
    private int _filterSequence;
    private Task _pendingFilterTask = Task.CompletedTask;

    // Enriquecimiento EPG en segundo plano (pautas 58 y 71): una sola
    // tarea en vuelo por lista+fuente (clave = hash de lista y
    // configuración EPG, nunca la URL). Repetir el enriquecimiento de
    // la misma lista y fuente mientras está en vuelo se coalesce en
    // la tarea existente; la secuencia solo invalida cuando cambia la
    // lista, la fuente o se pide refresco explícito. Tras un fallo en
    // segundo plano hay una espera antes de reintentar, para no
    // descargar en bucle contra un servidor que no responde.
    private int _epgSequence;
    private Task _pendingEpgTask = Task.CompletedTask;
    private string? _epgEnrichmentKey;
    private string? _epgFailureKey;
    private DateTimeOffset _epgFailureAt;
    private static readonly TimeSpan EpgFailureBackoff = TimeSpan.FromMinutes(2);

    // Carruseles de Inicio/Cine diferidos tras la primera ventana
    // (pauta 71): se construyen en segundo plano con secuencia, sin
    // bloquear la entrada; solo aplica el último lanzamiento.
    private int _carouselSequence;
    private Task _pendingCarouselTask = Task.CompletedTask;

    // Refresco de la lista en segundo plano (pauta 61): secuencia y
    // tarea del último lanzado, igual que el enriquecimiento EPG.
    private int _playlistRefreshSequence;
    private Task<string?> _pendingPlaylistRefreshTask = Task.FromResult<string?>(null);

    // Mientras se navega al reproductor, un segundo toque se ignora:
    // sin este guard dos GoToAsync concurrentes apilan dos PlayerPage
    // sonando a la vez. Se libera en finally.
    private bool _navigatingToPlayer;

    public ChannelsViewModel(ChannelsViewModelDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        _playlistService = dependencies.PlaylistService;
        _playlistStore = dependencies.PlaylistStore;
        _favouriteStore = dependencies.FavouriteStore;
        _historyStore = dependencies.HistoryStore;
        _playerViewModel = dependencies.PlayerViewModel;
        _appSettingsStore = dependencies.AppSettingsStore;
        _logger = dependencies.Logger;
        _epgService = dependencies.EpgService;
        _epgMatchStore = dependencies.EpgMatchStore;
        _epgDiagnosticsStore = dependencies.EpgDiagnosticsStore;
        _variantPicker = dependencies.VariantPicker;
        _playbackCoordinator = dependencies.PlaybackCoordinator;
        _logService = dependencies.LogService;
        _playlistCacheStore = dependencies.PlaylistCacheStore ?? NullPlaylistCacheStore.Instance;
        _notificationService = dependencies.NotificationService ?? NullNotificationService.Instance;
        _timeProvider = dependencies.TimeProvider;
        _playbackCoordinator.PlaybackChanged += OnPlaybackChanged;
    }

    public const string AllGroupsLabel = "Todos";

    // Elementos visibles por página al hacer scroll.
    public const int VisiblePageSize = 20;

    // Ventana que se crea de golpe: la visible más la siguiente al
    // entrar (20 + 20) y 40 más en cada scroll (pauta 70).
    public const int WindowSize = VisiblePageSize * 2;

    // Catálogo de la lista activa (motor de AmiIptvParser), o null si
    // aún no hay lista cargada. Guía, Cine y Series consultan sus
    // ventanas a través de los métodos de esta clase, que crean solo
    // los items de la ventana pedida.
    public PlaylistCatalog? Catalog => _catalog;

    // Lista activa cargada en memoria, con su configuración de EPG
    // (pauta 69): la Guía y Ajustes la usan para pedir su guía.
    public SavedPlaylist? ActivePlaylist => _activePlaylist;

    // Lista activa cargada y su nº de canales (pauta 66): Ajustes los
    // lee para su contador y se suscribe a sus cambios.
    [ObservableProperty]
    private string? _activePlaylistId;

    [ObservableProperty]
    private int _channelCount;

    // Ajuste de Ajustes (pauta 40): con él activado, los grupos de
    // adultos no se muestran en ninguna sección.
    public bool HideAdultContent => _hideAdultContent;

    public ObservableCollection<ChannelItemViewModel> VisibleChannels { get; } = [];

    public ObservableCollection<string> GroupNames { get; } = [];

    // Inicio: canales en directo, películas y series para los carruseles.
    public ObservableCollection<ChannelItemViewModel> NowPlayingItems { get; } = [];

    public ObservableCollection<ChannelItemViewModel> TopMovies { get; } = [];

    public ObservableCollection<ChannelItemViewModel> TopSeries { get; } = [];

    public ObservableCollection<ContentSection> MovieSections { get; } = [];

    public bool HasNoMovieSections => MovieSections.Count == 0;

    [ObservableProperty]
    private string _selectedGroupName = AllGroupsLabel;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private ChannelItemViewModel? _selectedChannel;

    // Serie seleccionada en SeriesPage: al elegirla se abre su detalle
    // (temporadas y episodios) y la selección se limpia.
    [ObservableProperty]
    private SeriesItem? _selectedSeriesGroup;

    [ObservableProperty]
    private string? _selectedGroup;

    [ObservableProperty]
    private bool _showFavouritesOnly;

    [ObservableProperty]
    private DomainContentKind? _filterKind;

    // Submenú de Favoritos: Canales (Live), Películas (Movie) o Series (Episode).
    [ObservableProperty]
    private DomainContentKind? _favouriteKind;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _hasNoPlaylist;

    // Reproductor en línea de Inicio: vacío hasta elegir un canal.
    [ObservableProperty]
    private string? _inlineSource;

    [ObservableProperty]
    private string? _inlineNowPlaying;

    [ObservableProperty]
    private ChannelItemViewModel? _inlineChannel;

    // El reproductor en línea debe estar sonando según el coordinador
    // (pauta 55): se liga al IsPlaying del ExoPlayerView.
    [ObservableProperty]
    private bool _inlineIsPlaying;

    public bool HasInlineChannel => InlineChannel is not null;

    public bool HasNoInlineChannel => InlineChannel is null;

    private PlaylistCatalogOptions CatalogOptions => new()
    {
        GroupRepeatedChannels = _groupChannels,
        HideSeparators = _hideSeparators,
        HideAdultContent = _hideAdultContent,
    };

    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        InitializeCoreAsync(forceRefresh: false, cancellationToken);

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        _initialized = false;
        ResetFilter();
        await InitializeAsync(cancellationToken);
    }

    // Fuerza la descarga de la lista activa aunque la copia esté
    // vigente (botón «Refrescar lista ahora» en Ajustes, pauta 53).
    public async Task RefreshPlaylistAsync(CancellationToken cancellationToken = default)
    {
        _initialized = false;
        ResetFilter();
        await InitializeCoreAsync(forceRefresh: true, cancellationToken);
    }

    // Refresco manual sin bloquear la UI (pauta 73): si ya hay una
    // lista en pantalla, la descarga va por debajo, sin spinner, y al
    // terminar se aplica sola y queda apuntada en «Notificaciones»
    // (inicio, éxito o error); devuelve el error en español o null si
    // fue bien. Sin lista en pantalla no hay nada que enseñar
    // mientras tanto, así que se carga bloqueando como antes. Si ya
    // hay un refresco en vuelo se espera a ese, sin descargar dos
    // veces.
    public async Task<string?> RefreshPlaylistInBackgroundAsync()
    {
        if (_activePlaylist is null || _catalog is null)
        {
            await RefreshPlaylistAsync();
            return string.IsNullOrWhiteSpace(ErrorMessage) ? null : ErrorMessage;
        }

        if (!_pendingPlaylistRefreshTask.IsCompleted)
        {
            return await WhenPlaylistRefreshedAsync();
        }

        SchedulePlaylistRefresh(_activePlaylist);
        return await WhenPlaylistRefreshedAsync();
    }

    private async Task InitializeCoreAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        await LoadAsync(forceRefresh, cancellationToken);
    }

    public Task EnterHomeTabAsync(CancellationToken cancellationToken = default) =>
        EnterTabAsync("Inicio", async token =>
        {
            await EnsureDisplaySettingsAsync(token);
            if (await ShouldResetFiltersAsync(token))
            {
                ResetFilter();
            }

            FilterKind = null;
            ShowFavouritesOnly = false;
        }, cancellationToken);

    public Task EnterChannelsTabAsync(CancellationToken cancellationToken = default) =>
        EnterTabAsync("Canales", async token =>
        {
            await EnsureDisplaySettingsAsync(token);
            if (await ShouldResetFiltersAsync(token))
            {
                ResetFilter();
            }
        }, cancellationToken);

    public Task EnterFavouritesTabAsync(CancellationToken cancellationToken = default) =>
        EnterTabAsync("Favoritos", async token =>
        {
            await EnsureDisplaySettingsAsync(token);
            if (await ShouldResetFiltersAsync(token))
            {
                ResetFilter();
            }

            FilterKind = null;
            ShowFavouritesOnly = true;
            FavouriteKind = DomainContentKind.Live;
        }, cancellationToken);

    public Task EnterMoviesTabAsync(CancellationToken cancellationToken = default) =>
        EnterTabAsync("Cine", async token =>
        {
            await EnsureDisplaySettingsAsync(token);
            if (await ShouldResetFiltersAsync(token))
            {
                ResetFilter();
            }

            ShowFavouritesOnly = false;
            FilterKind = DomainContentKind.Movie;
        }, cancellationToken);

    public Task EnterSeriesTabAsync(CancellationToken cancellationToken = default) =>
        EnterTabAsync("Series", async token =>
        {
            await EnsureDisplaySettingsAsync(token);
            if (await ShouldResetFiltersAsync(token))
            {
                ResetFilter();
            }

            ShowFavouritesOnly = false;
            FilterKind = DomainContentKind.Episode;
        }, cancellationToken);

    // Entrada común a cada pestaña: el spinner se activa al aparecer y
    // se cede una vez para que se pinte aunque la vista ya esté
    // cacheada e instantánea; al terminar la preparación se baja
    // siempre.
    private async Task EnterTabAsync(string sectionName, Func<CancellationToken, Task> prepare, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        ArgumentNullException.ThrowIfNull(prepare);
        _logService.LogInfo("Navegación", $"Entrando en {sectionName}.");
        BeginBusy();
        try
        {
            await Task.Yield();
            await prepare(cancellationToken);
            await InitializeAsync(cancellationToken);
        }
        finally
        {
            try
            {
                await WaitForPendingFilterAsync();
            }
            finally
            {
                EndBusy();
            }
        }
    }

    // Restablece el filtro una sola vez: mientras se cambian las
    // propiedades, ApplyFilter queda suprimido y se aplica al final.
    public void ResetFilter()
    {
        _suppressFilterApply = true;
        try
        {
            FilterKind = null;
            FavouriteKind = null;
            ShowFavouritesOnly = false;
            SelectedGroupName = AllGroupsLabel;
            SearchText = string.Empty;
        }
        finally
        {
            _suppressFilterApply = false;
        }

        ScheduleApplyFilter(FilterApplyMode.SkipIfUnchanged);
    }

    private Task<bool> ShouldResetFiltersAsync(CancellationToken cancellationToken) =>
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(cancellationToken);

    [RelayCommand]
    private async Task LoadAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        long loadStarted = _timeProvider.GetTimestamp();
        _playlistRefreshSequence++;
        BeginBusy();
        ErrorMessage = null;
        HasNoPlaylist = false;

        try
        {
            SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);
            if (active is null)
            {
                ClearLoadedPlaylistState();
                _logService.LogInfo("Lista", "Sin lista activa guardada.");
                return;
            }

            // Los ajustes de visualización se leen antes de cargar: el
            // catálogo nace ya con las opciones de la app.
            await ReadDisplaySettingsAsync(cancellationToken);
            (PlaylistCatalog? catalog, bool refreshInBackground) =
                await LoadPlaylistWithCacheAsync(active, forceRefresh, cancellationToken);
            if (catalog is null)
            {
                return;
            }

            _logService.LogInfo("Tiempos", $"Lista obtenida (copia local o descarga) en {ElapsedMilliseconds(loadStarted)} ms: {catalog.EntryCount} entradas.");
            await ApplyPlaylistAsync(active, catalog, resetGroup: true, cancellationToken);

            if (refreshInBackground)
            {
                SchedulePlaylistRefresh(active);
            }

            _logService.LogInfo("Tiempos", $"Lista lista para entrar en {ElapsedMilliseconds(loadStarted)} ms (sin esperar a la EPG).");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo cargar la lista.";
            _notificationService.Notify(NotificationLevel.Error, ErrorMessage);
            LogLoadFailed(ex);
            _logService.LogError("Lista", "No se pudo cargar la lista.", ex);
            _initialized = false;
        }
        finally
        {
            try
            {
                await WaitForPendingFilterAsync();
            }
            finally
            {
                EndBusy();
            }
        }
    }

    // Sin lista activa (p. ej. se borró la que estaba cargada) no
    // puede quedar visible ni reproducible el contenido anterior:
    // se limpia todo el estado de la lista cargada y se invalidan
    // los trabajos en segundo plano de esa lista (EPG, carruseles y
    // refiltro) subiendo sus secuencias.
    private void ClearLoadedPlaylistState()
    {
        HasNoPlaylist = true;
        ActivePlaylistId = null;
        ChannelCount = 0;
        _activePlaylist = null;
        _catalog = null;
        _ungroupedCatalog = null;
        _ungroupedSource = null;
        _epgSequence++;
        _carouselSequence++;
        _filterSequence++;
        _epgGuide = null;
        _epgResolved = false;
        _epgAppliedPlaylistId = null;
        _epgMatches = null;
        _epgMatchesChannelIdsHash = null;
        _epgMatchesSourceHash = null;
        _epgEnrichmentKey = null;
        _visibleTotal = 0;
        _nextSkip = 0;
        _lastAppliedSignature = null;
        SelectedChannel = null;
        SelectedSeriesGroup = null;
        VisibleChannels.Clear();
        GroupNames.Clear();
        GroupNames.Add(AllGroupsLabel);
        NowPlayingItems.Clear();
        TopMovies.Clear();
        TopSeries.Clear();
        MovieSections.Clear();
        OnPropertyChanged(nameof(HasNoMovieSections));
    }

    // Aplica un catálogo ya obtenido (copia local o descarga) a la UI:
    // grupos, primera ventana de items (pauta 70), carruseles de
    // Inicio/Cine por ventana y la EPG de la lista enriqueciéndose en
    // segundo plano (pautas 58 y 69). En el refresco en segundo plano
    // no se resetea el grupo seleccionado si sigue existiendo.
    private async Task ApplyPlaylistAsync(
        SavedPlaylist active,
        PlaylistCatalog catalog,
        bool resetGroup,
        CancellationToken cancellationToken)
    {
        long applyStarted = _timeProvider.GetTimestamp();
        IReadOnlyList<Uri> favourites = await _favouriteStore.GetAllAsync(cancellationToken);
        _favouriteUrls = favourites
            .Select(uri => uri.AbsoluteUri)
            .ToHashSet(StringComparer.Ordinal);

        bool playlistChanged = _activePlaylist?.Id != active.Id;
        _activePlaylist = active;
        _catalog = catalog.Options == CatalogOptions
            ? catalog
            : new PlaylistCatalog(catalog.Playlist, CatalogOptions, catalog.LoadedAt);
        _ungroupedCatalog = null;
        if (playlistChanged)
        {
            _epgGuide = null;
            _epgResolved = false;
            _epgAppliedPlaylistId = null;
            _epgMatches = null;
            _epgMatchesChannelIdsHash = null;
            _epgMatchesSourceHash = null;
        }

        ActivePlaylistId = active.Id;
        ChannelCount = _catalog.EntryCount;
        _channelsVersion++;
        RebuildGroupNames();

        if (resetGroup || !GroupNames.Contains(SelectedGroupName))
        {
            SelectedGroupName = AllGroupsLabel;
            SelectedGroup = null;
        }
        else
        {
            SelectedGroup = SelectedGroupName == AllGroupsLabel ? null : SelectedGroupName;
        }

        _logService.LogInfo("Lista", $"Lista cargada: {active.Name}, {_catalog.EntryCount} entradas, {GroupNames.Count - 1} grupos.");

        await ApplyFilterAsync(FilterApplyMode.Force);
        _logService.LogInfo("Tiempos", $"Primera ventana creada ({VisibleChannels.Count} items de {_visibleTotal}) en {ElapsedMilliseconds(applyStarted)} ms.");

        // Pauta 71: los carruseles ya no bloquean la entrada; se
        // construyen tras la primera ventana, en segundo plano.
        ScheduleHomeCarousels(applyStarted);
        ScheduleEpgEnrichment(active);
    }

    // Política de refresco de la lista (pautas 53, 61 y 67): cada
    // lista guardada tiene su copia local; si hay copia de la lista
    // activa, se entra con ella sin esperar a descargar nada (también
    // al cambiar de lista activa), aunque supere el intervalo o
    // «refrescar al arrancar» esté activado: en esos casos la descarga
    // se hace en segundo plano tras entrar y, si falla, se sigue con
    // la copia sin pantalla de error. Solo se descarga bloqueando sin
    // copia que mostrar o al forzar con «Refrescar lista ahora».
    private async Task<(PlaylistCatalog? Catalog, bool RefreshInBackground)> LoadPlaylistWithCacheAsync(
        SavedPlaylist active,
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        int intervalHours = Math.Max(1, await _appSettingsStore.GetPlaylistRefreshIntervalHoursAsync(cancellationToken));
        bool refreshOnStartup = await _appSettingsStore.GetRefreshPlaylistOnStartupAsync(cancellationToken);
        long cacheStarted = _timeProvider.GetTimestamp();
        PlaylistCatalog? cache = await _playlistCacheStore.GetAsync(active.Url, CatalogOptions, cancellationToken);
        if (cache is not null)
        {
            _logService.LogInfo("Tiempos", $"Copia local cargada en {ElapsedMilliseconds(cacheStarted)} ms: {cache.EntryCount} entradas.");
        }

        bool stale = cache is not null
            && (cache.LoadedAt is null
                || _timeProvider.GetUtcNow() - cache.LoadedAt.Value >= TimeSpan.FromHours(intervalHours));

        if (cache is not null && !forceRefresh)
        {
            _logService.LogInfo("Lista", $"Lista cacheada: {active.Name} (actualizada {cache.LoadedAt:dd/MM/yyyy HH:mm}).");
            return (cache, stale || refreshOnStartup);
        }

        // Descarga bloqueando (sin copia que enseñar o refresco
        // forzado sin lista en pantalla): queda apuntada en
        // «Notificaciones» (pauta 73).
        _notificationService.Notify(
            NotificationLevel.Info,
            $"Iniciando la carga de la lista «{active.Name}»…");
        Result<PlaylistCatalog> result = await _playlistService.LoadSavedAsync(active, CatalogOptions, cancellationToken);
        if (result.IsFailure || result.Value is null)
        {
            ErrorMessage = result.DomainError?.Message ?? "No se pudo cargar la lista.";
            if (cache is not null)
            {
                _notificationService.Notify(
                    NotificationLevel.Error,
                    $"No se pudo actualizar la lista «{active.Name}»: {ErrorMessage} Se usa la copia local.");
                _logService.LogWarning("Lista", $"No se pudo actualizar la lista activa ({active.Name}): {ErrorMessage}. Se usa la copia cacheada.");
                return (cache, false);
            }

            _notificationService.Notify(
                NotificationLevel.Error,
                $"No se pudo cargar la lista «{active.Name}»: {ErrorMessage}");
            _logService.LogWarning("Lista", $"No se pudo cargar la lista activa ({active.Name}): {ErrorMessage}");
            _initialized = false;
            return (null, false);
        }

        PlaylistCatalog catalog = result.Value;
        await _playlistCacheStore.SaveAsync(active.Url, catalog, cancellationToken);
        _notificationService.Notify(
            NotificationLevel.Success,
            $"Carga de la lista «{active.Name}» finalizada con éxito.");
        return (catalog, false);
    }

    // Refresco de la lista en segundo plano (pauta 61): descarga la
    // lista activa sin bloquear la entrada, guarda su copia y la
    // aplica si sigue siendo la activa. Si la descarga falla se sigue
    // con la copia local y el fallo solo va al registro.
    private void SchedulePlaylistRefresh(SavedPlaylist active)
    {
        int sequence = ++_playlistRefreshSequence;
        Task<string?> task = RefreshPlaylistInBackgroundAsync(sequence, active);
        _pendingPlaylistRefreshTask = task;
        _ = SafeFireAndForget.RunAsync(task, _logger);
    }

    // Espera al refresco en segundo plano en curso y devuelve su error
    // en español, o null si la lista se actualizó (pauta 73: Ajustes
    // lo usa para mostrar el resultado sin bloquear la UI).
    public async Task<string?> WhenPlaylistRefreshedAsync()
    {
        Task<string?> pending;
        string? error;
        do
        {
            pending = _pendingPlaylistRefreshTask;
            error = await pending;
        }
        while (!ReferenceEquals(pending, _pendingPlaylistRefreshTask));

        return error;
    }

    private async Task<string?> RefreshPlaylistInBackgroundAsync(int sequence, SavedPlaylist active)
    {
        // Inicio, éxito y error quedan en «Notificaciones» (pauta 73):
        // el refresco va por debajo, sin spinner ni bloquear la UI, y
        // al terminar la pantalla se actualiza sola.
        _notificationService.Notify(
            NotificationLevel.Info,
            $"Iniciando la actualización de la lista «{active.Name}»…");
        try
        {
            _logService.LogInfo("Lista", $"Actualizando la lista en segundo plano: {active.Name}.");
            Result<PlaylistCatalog> result = await _playlistService.LoadSavedAsync(active, CatalogOptions, CancellationToken.None);
            if (result.IsFailure || result.Value is null)
            {
                string error = result.DomainError?.Message ?? "No se pudo cargar la lista.";
                _notificationService.Notify(
                    NotificationLevel.Error,
                    $"No se pudo actualizar la lista «{active.Name}»: {error} Se sigue con la copia local.");
                _logService.LogWarning(
                    "Lista",
                    $"No se pudo actualizar la lista en segundo plano ({active.Name}): {error}. Se sigue con la copia local.");
                return error;
            }

            await _playlistCacheStore.SaveAsync(active.Url, result.Value, CancellationToken.None);
            if (sequence != _playlistRefreshSequence)
            {
                return "La lista cambió durante la actualización.";
            }

            await ApplyPlaylistAsync(active, result.Value, resetGroup: false, CancellationToken.None);
            _notificationService.Notify(
                NotificationLevel.Success,
                $"Actualización de la lista «{active.Name}» finalizada con éxito.");
            _logService.LogInfo("Lista", $"Lista actualizada en segundo plano: {active.Name}.");
            return null;
        }
        catch (Exception ex)
        {
            _notificationService.Notify(
                NotificationLevel.Error,
                $"No se pudo actualizar la lista «{active.Name}». Se sigue con la copia local.");
            _logService.LogWarning("Lista", $"La actualización en segundo plano falló ({active.Name}); se sigue con la copia local.", ex);
            return "No se pudo actualizar la lista.";
        }
    }

    // Carruseles de Inicio y secciones de Cine por ventana (pauta 70):
    // cada carrusel pide solo los items que muestra (Ahora TV 20,
    // Top 10, Recientes 10, 20 por grupo) con las consultas por
    // ventana de la librería, fuera del hilo de UI. Antes se recorría
    // la lista entera y las secciones de grupo llevaban todas sus
    // películas; ahora el resto se ve en «Ver todo». Desde la pauta 71
    // se construyen diferidos tras la primera ventana, en segundo
    // plano y con secuencia: entrar ya no espera a los carruseles y
    // un lanzamiento viejo (lista o ajustes ya cambiados) no aplica.
    private void ScheduleHomeCarousels(long applyStarted)
    {
        int sequence = ++_carouselSequence;
        PlaylistCatalog? catalog = _catalog;
        PlaylistCatalog? ungroupedCatalog = UngroupedCatalog();
        Task task = BuildHomeCarouselsAndSectionsAsync(sequence, catalog, ungroupedCatalog, applyStarted);
        _pendingCarouselTask = task;
        _ = SafeFireAndForget.RunAsync(task, _logger);
        _logService.LogInfo("Tiempos", "Carruseles diferidos tras la primera ventana (secuencia " + sequence + ").");
    }

    public async Task WhenCarouselsBuiltAsync()
    {
        Task pending;
        do
        {
            pending = _pendingCarouselTask;
            await pending;
        }
        while (!ReferenceEquals(pending, _pendingCarouselTask));
    }

    private async Task BuildHomeCarouselsAndSectionsAsync(
        int sequence,
        PlaylistCatalog? catalog,
        PlaylistCatalog? ungroupedCatalog,
        long applyStarted)
    {
        try
        {
            HomeSectionsResult result = await Task.Run(
                () => BuildHomeCarouselsAndSections(catalog, ungroupedCatalog));
            if (sequence != _carouselSequence)
            {
                return;
            }

            NowPlayingItems.Clear();
            foreach (ChannelItemViewModel item in result.NowPlaying)
            {
                RefreshCreatedItemState(item);
                NowPlayingItems.Add(item);
            }

            TopMovies.Clear();
            foreach (ChannelItemViewModel item in result.TopMovies)
            {
                RefreshCreatedItemState(item);
                TopMovies.Add(item);
            }

            TopSeries.Clear();
            foreach (ChannelItemViewModel item in result.TopSeries)
            {
                RefreshCreatedItemState(item);
                TopSeries.Add(item);
            }

            MovieSections.Clear();
            foreach (ContentSection section in result.MovieSections)
            {
                foreach (ChannelItemViewModel item in section.Items)
                {
                    RefreshCreatedItemState(item);
                }

                MovieSections.Add(section);
            }

            OnPropertyChanged(nameof(HasNoMovieSections));
            _logService.LogInfo("Tiempos", $"Carruseles creados (diferidos) en {ElapsedMilliseconds(applyStarted)} ms desde el inicio de la aplicación de la lista.");
        }
        catch (Exception ex)
        {
            _logService.LogWarning("Lista", "No se pudieron construir los carruseles de Inicio.", ex);
        }
    }

    private HomeSectionsResult BuildHomeCarouselsAndSections(
        PlaylistCatalog? catalog,
        PlaylistCatalog? ungroupedCatalog)
    {
        if (catalog is null)
        {
            return new HomeSectionsResult([], [], [], []);
        }

        // «Ahora TV» con la misma agrupación que Canales: una tarjeta
        // por canal repetido y popup de variantes al clicar. El
        // catálogo va capturado al lanzar: si la lista cambia mientras
        // se construye, la secuencia descarta el resultado.
        List<ChannelItemViewModel> nowPlaying = QueryWindow(
            DomainContentKind.Live, group: null, search: null, favouritesOnly: false,
            skip: 0, take: 20, PlaylistSortOrder.PlaylistOrder, ungrouped: false,
            catalogOverride: catalog).Items;
        (List<ChannelItemViewModel> topMovies, int movieTotal) = QueryWindow(
            DomainContentKind.Movie, group: null, search: null, favouritesOnly: false,
            skip: 0, take: 10, PlaylistSortOrder.PlaylistOrder, ungrouped: true,
            catalogOverride: ungroupedCatalog ?? catalog);
        List<ChannelItemViewModel> topSeries = QueryWindow(
            DomainContentKind.Episode, group: null, search: null, favouritesOnly: false,
            skip: 0, take: 10, PlaylistSortOrder.PlaylistOrder, ungrouped: true,
            catalogOverride: ungroupedCatalog ?? catalog).Items;

        var sections = new List<ContentSection>();
        if (movieTotal > 0)
        {
            sections.Add(new ContentSection("Top 10", topMovies));
            int recentSkip = Math.Max(0, movieTotal - 10);
            List<ChannelItemViewModel> recent = QueryWindow(
                DomainContentKind.Movie, group: null, search: null, favouritesOnly: false,
                skip: recentSkip, take: 10, PlaylistSortOrder.PlaylistOrder, ungrouped: true,
                catalogOverride: ungroupedCatalog ?? catalog).Items;
            recent.Reverse();
            sections.Add(new ContentSection("Recientes", recent));
            foreach (string group in catalog.Groups(LibraryContentKind.Movie).Take(3))
            {
                List<ChannelItemViewModel> groupMovies = QueryWindow(
                    DomainContentKind.Movie, group, search: null, favouritesOnly: false,
                    skip: 0, take: 20, PlaylistSortOrder.PlaylistOrder, ungrouped: true,
                    catalogOverride: ungroupedCatalog ?? catalog).Items;
                if (groupMovies.Count > 0)
                {
                    sections.Add(new ContentSection(group, groupMovies));
                }
            }
        }

        return new HomeSectionsResult(nowPlaying, topMovies, topSeries, sections);
    }

    private sealed record HomeSectionsResult(
        List<ChannelItemViewModel> NowPlaying,
        List<ChannelItemViewModel> TopMovies,
        List<ChannelItemViewModel> TopSeries,
        List<ContentSection> MovieSections);

    // Slide de grupos (GroupNames): "Todos" primero y luego los grupos
    // con al menos una entrada visible del catálogo (la librería ya
    // quita los de solo separadores y, con el ajuste activado, los de
    // adultos) y con título real (pauta 79: un grupo de solo entradas
    // «() [ES]» no se muestra).
    private void RebuildGroupNames()
    {
        GroupNames.Clear();
        GroupNames.Add(AllGroupsLabel);
        foreach (string group in GroupsWithRealTitle(kind: null))
        {
            GroupNames.Add(group);
        }
    }

    // Grupos que tienen al menos un canal en directo con título real,
    // en orden de aparición (la Guía; "Todos" lo añade quien muestra
    // el slide).
    public IReadOnlyList<string> LiveGroupNames() =>
        GroupsWithRealTitle(LibraryContentKind.Live);

    // Grupos que tienen al menos una película con título real, en
    // orden de aparición ("Todos" lo añade quien muestra el slide).
    public IReadOnlyList<string> MovieGroupNames() =>
        GroupsWithRealTitle(LibraryContentKind.Movie);

    // Grupos que tienen al menos una serie con título real, en orden
    // de aparición. Construir el índice de series recorre los
    // episodios: quien llama lo hace fuera del hilo de UI.
    public IReadOnlyList<string> SeriesGroupNames()
    {
        if (_catalog is null)
        {
            return [];
        }

        var withRealSeries = new HashSet<string>(StringComparer.Ordinal);
        foreach (SeriesItem series in AllSeries(groupName: null, searchText: null))
        {
            if (!EntryTitle.HasRealTitle(series.Title))
            {
                continue;
            }

            foreach (string group in series.Groups)
            {
                withRealSeries.Add(group);
            }
        }

        return _catalog.SeriesGroups()
            .Where(withRealSeries.Contains)
            .ToList();
    }

    // Grupos del catálogo (ya sin separadores ni, con el ajuste,
    // adultos) que tienen al menos una entrada con título real del
    // tipo pedido, o de cualquier tipo si kind es null (pauta 79).
    // Una pasada sobre las entradas, sin crear items.
    private List<string> GroupsWithRealTitle(LibraryContentKind? kind)
    {
        if (_catalog is null)
        {
            return [];
        }

        var withRealTitle = new HashSet<string>(StringComparer.Ordinal);
        foreach (PlaylistEntry entry in _catalog.Playlist.Entries)
        {
            if ((kind is null || entry.Kind == kind.Value)
                && !string.IsNullOrWhiteSpace(entry.Group)
                && EntryTitle.HasRealTitle(entry.Title))
            {
                withRealTitle.Add(entry.Group);
            }
        }

        return _catalog.Groups(kind)
            .Where(withRealTitle.Contains)
            .ToList();
    }

    // Ventana de películas para el «Ver todo» de Cine: ordenadas
    // alfabéticamente, dentro del grupo marcado si hay uno y con la
    // búsqueda dentro de ese grupo. Solo se crean los items de la
    // ventana (pauta 70). Cálculo CPU: quien llama lo corre fuera del
    // hilo de UI.
    public (IReadOnlyList<ChannelItemViewModel> Items, int Total) QueryMoviesWindow(
        string? groupName,
        string? searchText,
        int skip,
        int take) =>
        QueryWindow(
            DomainContentKind.Movie,
            string.IsNullOrWhiteSpace(groupName) || groupName == AllGroupsLabel ? null : groupName,
            searchText,
            favouritesOnly: false,
            skip,
            take,
            PlaylistSortOrder.Title,
            ungrouped: true);

    // Ventana de canales en directo para la Guía, con la agrupación de
    // Ajustes. Solo se crean los items de la ventana (pauta 70).
    public (IReadOnlyList<ChannelItemViewModel> Items, int Total) QueryLiveWindow(
        string? groupName,
        int skip,
        int take) =>
        QueryWindow(
            DomainContentKind.Live,
            string.IsNullOrWhiteSpace(groupName) || groupName == AllGroupsLabel ? null : groupName,
            search: null,
            favouritesOnly: false,
            skip,
            take,
            PlaylistSortOrder.PlaylistOrder,
            ungrouped: false);

    // Ventana de series agrupadas para la lista de Series, ordenadas
    // alfabéticamente por la librería. Solo se devuelven las series de
    // la ventana (pauta 70). Pauta 79: las series sin título real
    // (episodios «() [ES] S01E01») se omiten; SeriesQuery de la
    // librería no lleva predicado, así que el filtro va en la app
    // sobre el índice ya construido, sin crear items de más.
    public (IReadOnlyList<SeriesItem> Items, int Total) QuerySeriesWindow(
        string? groupName,
        string? searchText,
        int skip,
        int take)
    {
        var real = AllSeries(groupName, searchText)
            .Where(series => EntryTitle.HasRealTitle(series.Title))
            .ToList();
        return (real.Skip(skip)
            .Take(take)
            .ToList(), real.Count);
    }

    // Todas las series que casan grupo/búsqueda, del índice de la
    // librería (los SeriesItem ya existen ahí; no se crea ningún
    // item de UI). Una sola consulta: QuerySeries recorre el índice
    // entero en cada llamada, así que paginar aquí sería cuadrático.
    private List<SeriesItem> AllSeries(string? groupName, string? searchText)
    {
        if (_catalog is null)
        {
            return [];
        }

        SeriesPage page = _catalog.QuerySeries(new SeriesQuery
        {
            Group = string.IsNullOrWhiteSpace(groupName) || groupName == AllGroupsLabel ? null : groupName,
            SearchText = searchText,
            Skip = 0,
            Take = int.MaxValue,
        });
        return page.Items.ToList();
    }

    // Una serie por su clave, para su detalle, o null si no existe o
    // no tiene título real (pauta 79: no se abre su detalle).
    public SeriesItem? FindSeries(string seriesKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seriesKey);
        SeriesItem? found = AllSeries(groupName: null, searchText: null)
            .FirstOrDefault(series => series.Key == seriesKey);
        return found is not null && EntryTitle.HasRealTitle(found.Title) ? found : null;
    }

    // Item de una entrada suelta (episodio de una serie, ficha por
    // URL): favorito y EPG aplicados como en cualquier ventana.
    public ChannelItemViewModel CreateItem(PlaylistEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ChannelItemViewModel item = CreateItemCore(entry);
        ApplyEpgToItem(item);
        return item;
    }

    // Item por URL de stream, para las fichas de película y episodio:
    // se localiza la entrada en el catálogo y se crea su item, sin
    // crear items de nada más. Pauta 78: películas y episodios nunca
    // llevan variantes (antes la ficha de una película «() [ES]»
    // ofrecía a elegir entre sus variantes agrupadas); solo un canal
    // en directo se crea con sus variantes agrupadas. Pauta 79: una
    // entrada sin título real no se abre.
    public ChannelItemViewModel? FindItemByStreamUrl(Uri streamUrl)
    {
        ArgumentNullException.ThrowIfNull(streamUrl);
        if (_catalog is null)
        {
            return null;
        }

        PlaylistEntry? entry = _catalog.Playlist.Entries
            .FirstOrDefault(candidate => ResolveStreamUrl(candidate) == streamUrl);
        if (entry is null || !EntryTitle.HasRealTitle(entry.Title))
        {
            return null;
        }

        if (entry.Kind is not LibraryContentKind.Live)
        {
            return CreateItem(entry);
        }

        string key = ChannelGrouping.GroupKey(entry);
        PlaylistPage page = _catalog.Query(new PlaylistQuery
        {
            Kind = entry.Kind,
            Filter = candidate => EntryTitle.HasRealTitle(candidate.Title)
                && ChannelGrouping.GroupKey(candidate) == key,
            Skip = 0,
            Take = 1,
        });
        return page.Items.Length == 0
            ? CreateItem(entry)
            : CreateItem(page.Items[0], entry);
    }

    // Consulta por ventana sobre el catálogo: filtra por tipo, grupo,
    // búsqueda y favoritos (predicado de la app) y crea solo los
    // ChannelItemViewModel de la ventana pedida. Sin tipo (Inicio y
    // Canales sin filtro) se consultan los tres tipos y se mezcla por
    // orden de lista, creando items solo de la ventana final.
    // Pautas 77-79: el predicado omite siempre las entradas sin título
    // real, y la agrupación por variantes es solo para canales en
    // directo: películas y episodios se consultan en el catálogo sin
    // agrupar, cada entrada suelta, nunca fundidas con variantes.
    private (List<ChannelItemViewModel> Items, int Total) QueryWindow(
        DomainContentKind? kind,
        string? group,
        string? search,
        bool favouritesOnly,
        int skip,
        int take,
        PlaylistSortOrder sortOrder,
        bool ungrouped,
        PlaylistCatalog? catalogOverride = null)
    {
        PlaylistCatalog? catalog = catalogOverride ?? _catalog;
        if (catalog is null)
        {
            return ([], 0);
        }

        Func<PlaylistEntry, bool> filter = favouritesOnly
            ? entry => EntryTitle.HasRealTitle(entry.Title)
                && _favouriteUrls.Contains(ResolveStreamUrl(entry).AbsoluteUri)
            : entry => EntryTitle.HasRealTitle(entry.Title);

        if (kind is not null)
        {
            PlaylistCatalog kindCatalog = ungrouped || kind.Value is not DomainContentKind.Live
                ? UngroupedCatalog(catalog)
                : catalog;
            PlaylistPage page = kindCatalog.Query(new PlaylistQuery
            {
                Kind = MapKind(kind.Value),
                Group = group,
                SearchText = search,
                Filter = filter,
                Skip = skip,
                Take = take,
                SortOrder = sortOrder,
            });
            return (page.Items
                .Select(item => CreateItem(item))
                .ToList(), page.TotalCount);
        }

        var merged = new List<PlaylistItem>();
        int total = 0;
        foreach (LibraryContentKind libraryKind in Enum.GetValues<LibraryContentKind>())
        {
            PlaylistCatalog kindCatalog = ungrouped || libraryKind is not LibraryContentKind.Live
                ? UngroupedCatalog(catalog)
                : catalog;
            PlaylistPage page = kindCatalog.Query(new PlaylistQuery
            {
                Kind = libraryKind,
                Group = group,
                SearchText = search,
                Filter = filter,
                Skip = 0,
                Take = skip + take,
                SortOrder = sortOrder,
            });
            total += page.TotalCount;
            merged.AddRange(page.Items);
        }

        var items = merged
            .OrderBy(item => item.Entry.Number)
            .Skip(skip)
            .Take(take)
            .Select(item => CreateItem(item))
            .ToList();
        return (items, total);
    }

    private PlaylistCatalog? UngroupedCatalog() =>
        _catalog is null ? null : UngroupedCatalog(_catalog);

    // Variante sin agrupar de un catálogo (películas y episodios
    // sueltos, pautas 77-78), construida una sola vez por catálogo
    // origen y reutilizada en las consultas siguientes.
    private PlaylistCatalog UngroupedCatalog(PlaylistCatalog catalog)
    {
        if (!catalog.Options.GroupRepeatedChannels)
        {
            return catalog;
        }

        if (_ungroupedCatalog is not null && ReferenceEquals(_ungroupedSource, catalog))
        {
            return _ungroupedCatalog;
        }

        _ungroupedSource = catalog;
        _ungroupedCatalog = new PlaylistCatalog(
            catalog.Playlist,
            catalog.Options with { GroupRepeatedChannels = false },
            catalog.LoadedAt);
        return _ungroupedCatalog;
    }

    // Item de un elemento del catálogo: el representante con sus
    // variantes y etiquetas únicas, favorito y EPG aplicados. Pauta
    // 78: las variantes solo existen en canales en directo; una
    // película o un episodio nunca lleva selector de variantes,
    // aunque el catálogo agrupado lo hubiera fundido con otros.
    private ChannelItemViewModel CreateItem(PlaylistItem item, PlaylistEntry? preferredEntry = null)
    {
        var variants = item.Variants.ToList();
        if (preferredEntry is not null)
        {
            int preferredIndex = variants.FindIndex(entry => entry.Number == preferredEntry.Number);
            if (preferredIndex > 0)
            {
                variants.RemoveAt(preferredIndex);
                variants.Insert(0, preferredEntry);
            }
        }

        ChannelItemViewModel representative = CreateItemCore(variants[0]);
        if (variants.Count > 1 && variants[0].Kind is LibraryContentKind.Live)
        {
            representative.Variants = variants
                .Select(CreateItemCore)
                .ToList();
            representative.VariantLabels = ChannelGrouping.VariantLabels(variants);
            foreach (ChannelItemViewModel variant in representative.Variants)
            {
                ApplyEpgToItem(variant);
            }
        }

        ApplyEpgToItem(representative);
        return representative;
    }

    private ChannelItemViewModel CreateItemCore(PlaylistEntry entry)
    {
        Uri streamUrl = ResolveStreamUrl(entry);
        return new ChannelItemViewModel(
            new Channel(
                entry.Number,
                entry.Title,
                streamUrl,
                entry.LogoUrl,
                entry.Group,
                MapKind(entry.Kind),
                entry.TvgId,
                entry.Duration),
            ToggleFavouriteCommand,
            ShowChannelInfoCommand,
            PlayInlineCommand)
        {
            IsFavourite = _favouriteUrls.Contains(streamUrl.AbsoluteUri),
        };
    }

    // La URL del stream puede venir relativa a la de la lista: se
    // resuelve contra ella, como hacía el motor propio, para que
    // favoritos, historial y matching EPG sigan usando la URL absoluta.
    private Uri ResolveStreamUrl(PlaylistEntry entry) =>
        entry.Url.IsAbsoluteUri || _activePlaylist is null
            ? entry.Url
            : new Uri(_activePlaylist.Url, entry.Url);

    private static LibraryContentKind MapKind(DomainContentKind kind) =>
        kind switch
        {
            DomainContentKind.Movie => LibraryContentKind.Movie,
            DomainContentKind.Episode => LibraryContentKind.Episode,
            _ => LibraryContentKind.Live,
        };

    private static DomainContentKind MapKind(LibraryContentKind kind) =>
        kind switch
        {
            LibraryContentKind.Movie => DomainContentKind.Movie,
            LibraryContentKind.Episode => DomainContentKind.Episode,
            _ => DomainContentKind.Live,
        };

    // Lanza el enriquecimiento EPG sin esperar (pauta 58) y guarda su
    // tarea para quien sí puede esperar (tests). Pauta 71: una sola
    // tarea en vuelo por lista+fuente; repetir el lanzamiento de la
    // misma lista y fuente mientras está en vuelo se coalesce en la
    // tarea existente (antes cada ApplyPlaylist lanzaba otro, el
    // primero se descartaba por secuencia y el segundo redescargaba).
    // La secuencia solo invalida al cambiar de lista o de fuente, o
    // en un refresco explícito. Tras un fallo en segundo plano se
    // espera EpgFailureBackoff antes de reintentar en segundo plano.
    private void ScheduleEpgEnrichment(SavedPlaylist active) =>
        ScheduleEpgEnrichment(active, explicitRefresh: false);

    private void ScheduleEpgEnrichment(SavedPlaylist active, bool explicitRefresh)
    {
        string key = EpgEnrichmentKey(active);
        if (!explicitRefresh
            && string.Equals(key, _epgEnrichmentKey, StringComparison.Ordinal)
            && !_pendingEpgTask.IsCompleted)
        {
            _logService.LogInfo("Tiempos", $"Enriquecimiento EPG coalescido con el ya en vuelo (secuencia {_epgSequence}, clave {key[..8]}).");
            return;
        }

        if (!explicitRefresh
            && string.Equals(key, _epgFailureKey, StringComparison.Ordinal)
            && _timeProvider.GetUtcNow() - _epgFailureAt < EpgFailureBackoff)
        {
            _logService.LogInfo("EPG", $"Enriquecimiento EPG en espera tras el último fallo (clave {key[..8]}); no se reintenta todavía.");
            return;
        }

        if (explicitRefresh || !string.Equals(key, _epgEnrichmentKey, StringComparison.Ordinal))
        {
            _epgSequence++;
        }

        if (explicitRefresh)
        {
            _epgFailureKey = null;
        }

        _epgEnrichmentKey = key;
        int sequence = _epgSequence;
        Task task = EnrichEpgAsync(sequence, active, key, explicitRefresh, CancellationToken.None);
        _pendingEpgTask = task;
        _ = SafeFireAndForget.RunAsync(task, _logger);
    }

    // Clave lista+fuente del enriquecimiento: hash de la lista y su
    // configuración EPG. Nunca se registra la URL (puede llevar
    // credenciales); en logs va solo el principio del hash.
    private static string EpgEnrichmentKey(SavedPlaylist active)
    {
        string fingerprint = string.Join(
            "|",
            active.Id,
            active.EpgMode?.ToString() ?? string.Empty,
            active.EpgCustomUrl ?? string.Empty,
            active.Url.AbsoluteUri);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    // Reaplica la EPG de la lista activa sin recargar la lista: lo
    // llama Ajustes al refrescar su guía (la configuración por lista
    // se edita en «Mis listas», pauta 72, y al guardar la activa se
    // recarga con ReloadAsync). Es explícito: invalida el
    // enriquecimiento en vuelo y salta la espera tras fallo.
    public void ScheduleEpgRefresh()
    {
        if (_activePlaylist is not null)
        {
            ScheduleEpgEnrichment(_activePlaylist, explicitRefresh: true);
        }
    }

    public async Task WhenEpgEnrichedAsync()
    {
        Task pending;
        do
        {
            pending = _pendingEpgTask;
            await pending;
        }
        while (!ReferenceEquals(pending, _pendingEpgTask));
    }

    private long ElapsedMilliseconds(long startedTimestamp) =>
        (long)_timeProvider.GetElapsedTime(startedTimestamp).TotalMilliseconds;

    private void MarkEpgFailure(string key)
    {
        _epgFailureKey = key;
        _epgFailureAt = _timeProvider.GetUtcNow();
    }

    // La EPG nunca rompe la carga de la lista y nunca la bloquea: se
    // resuelve la guía de la lista activa (su copia local si es de su
    // fuente, descarga si no hay o caducó), se carga o construye su
    // matching y se aplica el programa a los items ya creados; los que
    // se creen después nacen con su programa (CreateItem). Un fallo
    // posterior en segundo plano no anula una guía ya aplicada de la
    // misma lista (pauta 71): se sigue con ella y se reintenta tras
    // la espera. En refresco explícito (cambio de configuración) sin
    // guía disponible, los programas antiguos sí desaparecen.
    private async Task EnrichEpgAsync(
        int sequence,
        SavedPlaylist active,
        string key,
        bool explicitRefresh,
        CancellationToken cancellationToken)
    {
        long epgStarted = _timeProvider.GetTimestamp();
        try
        {
            bool refreshFailed = false;
            EpgGuide? guide = await _epgService.GetCachedGuideAsync(active, cancellationToken);
            if (guide is null)
            {
                // Sin guía guardada toca descargar: inicio, éxito y
                // error quedan en «Notificaciones» (pauta 73). Con
                // guía guardada vigente no se apunta nada, para no
                // llenar el registro en cada arranque.
                _notificationService.Notify(
                    NotificationLevel.Info,
                    $"Iniciando la carga de la EPG de «{active.Name}»…");
                Result<EpgGuide> loaded = await _epgService.RefreshAsync(active, cancellationToken);
                if (loaded is { IsSuccess: true, Value: not null })
                {
                    guide = loaded.Value;
                    _notificationService.Notify(
                        NotificationLevel.Success,
                        $"Carga de la EPG de «{active.Name}» finalizada con éxito.");
                }
                else
                {
                    refreshFailed = true;
                    _notificationService.Notify(
                        NotificationLevel.Error,
                        $"No se pudo cargar la EPG de «{active.Name}»: {loaded.DomainError?.Message ?? "sin detalle"}");
                    _logService.LogWarning("EPG", $"No se pudo obtener la guía de {active.Name}: {loaded.DomainError?.Message ?? "sin detalle"}");
                }
            }
            else
            {
                (guide, refreshFailed) = await RefreshEpgIfExpiredAsync(active, guide, cancellationToken);
            }

            if (sequence != _epgSequence)
            {
                _logService.LogInfo("Tiempos", $"Enriquecimiento EPG descartado por secuencia ({sequence} != {_epgSequence}, clave {key[..8]}).");
                return;
            }

            if (_catalog is not null)
            {
                await LoadOrBuildMatchesAndDiagnosticsAsync(sequence, active, guide, _catalog, cancellationToken);
                if (sequence != _epgSequence)
                {
                    return;
                }
            }

            if (guide is null
                && !explicitRefresh
                && _epgGuide is not null
                && string.Equals(_epgAppliedPlaylistId, active.Id, StringComparison.Ordinal))
            {
                ApplyEpgToCreatedItems();
                MarkEpgFailure(key);
                _logService.LogWarning("EPG", $"Se conserva la guía ya aplicada de {active.Name} tras el fallo; se reintentará más tarde.");
                _logService.LogInfo("Tiempos", $"EPG en segundo plano terminada en {ElapsedMilliseconds(epgStarted)} ms (secuencia {sequence}, guía conservada).");
                return;
            }

            _epgGuide = guide;
            _epgResolved = true;
            _epgAppliedPlaylistId = guide is null ? null : active.Id;
            ApplyEpgToCreatedItems();

            if (guide is null)
            {
                MarkEpgFailure(key);
                _logService.LogInfo("EPG", $"Sin guía EPG para la lista {active.Name}.");
            }
            else
            {
                if (refreshFailed)
                {
                    MarkEpgFailure(key);
                }
                else if (string.Equals(key, _epgFailureKey, StringComparison.Ordinal))
                {
                    _epgFailureKey = null;
                }

                int withProgramme = CreatedItems().Count(item => item.HasEpgProgramme);
                _logService.LogInfo("EPG", $"EPG aplicada a la lista {active.Name}: {withProgramme} de {CreatedItems().Count} items creados con programa en emisión.");
            }

            _logService.LogInfo("Tiempos", $"EPG en segundo plano terminada en {ElapsedMilliseconds(epgStarted)} ms (secuencia {sequence}, host {guide?.SourceHost ?? "-"}, fuente {ShortHash(guide?.SourceHash)}).");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogEpgFailed(ex);
            _logService.LogWarning("EPG", "No se pudo aplicar la EPG a la lista.", ex);
            if (sequence == _epgSequence)
            {
                MarkEpgFailure(key);
                if (!explicitRefresh
                    && _epgGuide is not null
                    && string.Equals(_epgAppliedPlaylistId, active.Id, StringComparison.Ordinal))
                {
                    ApplyEpgToCreatedItems();
                }
                else
                {
                    _epgGuide = null;
                    _epgResolved = true;
                    _epgAppliedPlaylistId = null;
                    _epgMatches = null;
                    _epgMatchesChannelIdsHash = null;
                    _epgMatchesSourceHash = null;
                    ApplyEpgToCreatedItems();
                }
            }
        }
    }

    private static string ShortHash(string? hash) =>
        string.IsNullOrEmpty(hash) ? "-" : hash[..Math.Min(8, hash.Length)];

    // Items ya creados en pantalla (ventana visible, carruseles,
    // secciones y el del reproductor en línea), sin duplicados: son
    // los únicos a los que hay que aplicar la EPG al resolverla
    // (pauta 70).
    private List<ChannelItemViewModel> CreatedItems()
    {
        var seen = new HashSet<ChannelItemViewModel>(ReferenceEqualityComparer.Instance);
        var items = new List<ChannelItemViewModel>();
        void Add(ChannelItemViewModel? item)
        {
            if (item is not null && seen.Add(item))
            {
                items.Add(item);
                if (item.Variants is not null)
                {
                    foreach (ChannelItemViewModel variant in item.Variants)
                    {
                        Add(variant);
                    }
                }
            }
        }

        foreach (ChannelItemViewModel item in VisibleChannels)
        {
            Add(item);
        }

        foreach (ChannelItemViewModel item in NowPlayingItems)
        {
            Add(item);
        }

        foreach (ChannelItemViewModel item in TopMovies)
        {
            Add(item);
        }

        foreach (ChannelItemViewModel item in TopSeries)
        {
            Add(item);
        }

        foreach (ContentSection section in MovieSections)
        {
            foreach (ChannelItemViewModel item in section.Items)
            {
                Add(item);
            }
        }

        Add(InlineChannel);
        return items;
    }

    private void ApplyEpgToCreatedItems()
    {
        foreach (ChannelItemViewModel item in CreatedItems())
        {
            ApplyEpgToItem(item);
        }
    }

    private Channel ToChannel(PlaylistEntry entry) =>
        new(
            entry.Number,
            entry.Title,
            ResolveStreamUrl(entry),
            entry.LogoUrl,
            entry.Group,
            MapKind(entry.Kind),
            entry.TvgId,
            entry.Duration);

    // Refresco automático por periodicidad: si la guía de la lista es
    // más antigua que el intervalo de Ajustes (24 h por defecto), se
    // descarga de nuevo en segundo plano. Si falla, se sigue con la
    // copia guardada (caducada pero usable) y se marca el fallo para
    // la espera entre reintentos.
    private async Task<(EpgGuide Guide, bool RefreshFailed)> RefreshEpgIfExpiredAsync(
        SavedPlaylist active,
        EpgGuide guide,
        CancellationToken cancellationToken)
    {
        int intervalHours = await _appSettingsStore.GetEpgRefreshIntervalHoursAsync(cancellationToken);
        if (intervalHours <= 0)
        {
            intervalHours = IAppSettingsStore.DefaultEpgRefreshIntervalHours;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (guide.LoadedAt.AddHours(intervalHours) > now)
        {
            return (guide, false);
        }

        _notificationService.Notify(
            NotificationLevel.Info,
            $"Iniciando la actualización de la EPG de «{active.Name}»…");
        Result<EpgGuide> refreshed = await _epgService.RefreshAsync(active, cancellationToken);
        if (refreshed is { IsSuccess: true, Value: not null })
        {
            _notificationService.Notify(
                NotificationLevel.Success,
                $"Actualización de la EPG de «{active.Name}» finalizada con éxito.");
            return (refreshed.Value, false);
        }

        _notificationService.Notify(
            NotificationLevel.Error,
            $"No se pudo actualizar la EPG de «{active.Name}»: {refreshed.DomainError?.Message ?? "sin detalle"} Se sigue con la guía guardada.");
        LogEpgRefreshFailed(refreshed.DomainError?.Message ?? "No se pudo refrescar la guía.");
        _logService.LogWarning("EPG", $"No se pudo refrescar la guía caducada de {active.Name}; se sigue con la copia guardada.");
        return (guide, true);
    }

    // Matching persistido por lista (pautas 69 y 71) y registro de
    // diagnóstico en una sola pasada sobre los canales en directo,
    // fuera del hilo de UI: el matching guardado se reutiliza si es de
    // esta lista y fuente y la guía tiene los mismos ids de canal
    // (aunque se haya redescargado con fecha nueva); si no, se
    // construye y se guarda, también vacío. Los ejemplos del
    // diagnóstico van acotados y los títulos repetidos comparten
    // cálculo (match y conflicto a la vez).
    private async Task LoadOrBuildMatchesAndDiagnosticsAsync(
        int sequence,
        SavedPlaylist active,
        EpgGuide? guide,
        PlaylistCatalog catalog,
        CancellationToken cancellationToken)
    {
        EpgMatchSet? saved = guide is null
            ? null
            : await _epgMatchStore.GetAsync(active.Id, cancellationToken);
        bool reuse = guide is not null && saved is not null && IsReusableMatchSet(saved, active, guide);

        long matchingStarted = _timeProvider.GetTimestamp();
        EpgMatchingResult result = await Task.Run(
            () => BuildMatchesAndDiagnostics(active, catalog, guide, reuse ? saved : null),
            cancellationToken);
        if (sequence != _epgSequence)
        {
            return;
        }

        _logService.LogInfo(
            "Tiempos",
            $"Matching EPG {(reuse ? "reutilizado" : "construido")} y diagnóstico en {ElapsedMilliseconds(matchingStarted)} ms: {result.MatchedCount} canales con match, {result.ConflictCount} conflictos (host {guide?.SourceHost ?? "-"}, fuente {ShortHash(guide?.SourceHash)}).");

        if (guide is not null)
        {
            _epgMatches = result.Matches;
            _epgMatchesChannelIdsHash = ChannelIdsHashOf(guide);
            _epgMatchesSourceHash = guide.SourceHash;
            if (!reuse)
            {
                try
                {
                    await _epgMatchStore.SaveAsync(
                        new EpgMatchSet(
                            active.Id,
                            guide.LoadedAt,
                            result.Matches
                                .Select(pair => new EpgChannelMatch(pair.Key, pair.Value))
                                .ToList(),
                            guide.SourceHash,
                            ChannelIdsHashOf(guide)),
                        cancellationToken);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    // No guardar el matching no impide aplicar la guía.
                    _logService.LogWarning("EPG", "No se pudo guardar el matching EPG en local.", ex);
                }
            }
        }

        try
        {
            await _epgDiagnosticsStore.SaveAsync(result.Report, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogEpgDiagnosticsFailed(ex);
        }
    }

    private static bool IsReusableMatchSet(EpgMatchSet saved, SavedPlaylist active, EpgGuide guide) =>
        saved.PlaylistId == active.Id
        && string.Equals(saved.SourceHash, guide.SourceHash, StringComparison.Ordinal)
        && (saved.ChannelIdsHash is not null
            ? string.Equals(saved.ChannelIdsHash, ChannelIdsHashOf(guide), StringComparison.Ordinal)
            : saved.EpgLoadedAt == guide.LoadedAt);

    // Hash de ids de canal calculado una vez por guía en memoria.
    private static readonly ConditionalWeakTable<EpgGuide, string> ChannelIdsHashes = new();

    private static string ChannelIdsHashOf(EpgGuide guide) =>
        ChannelIdsHashes.GetValue(guide, static guide => guide.ComputeChannelIdsHash());

    private sealed record EpgMatchingResult(
        Dictionary<string, string> Matches,
        string Report,
        int MatchedCount,
        int ConflictCount);

    // Una pasada: matching (o reutilización del guardado) y
    // diagnóstico comparten recorrido y caché por título|tvg-id|logo.
    // "Con match" cuenta los canales en directo que casan con un canal
    // EPG; "sin match", los que no casan con ninguno. Solo se guarda
    // el host de la fuente EPG, nunca la URL.
    private EpgMatchingResult BuildMatchesAndDiagnostics(
        SavedPlaylist active,
        PlaylistCatalog catalog,
        EpgGuide? guide,
        EpgMatchSet? saved)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        string epgHost = guide?.SourceHost ?? "-";
        int epgChannelCount = guide?.ProgrammesByChannel.Count ?? 0;
        string loadedAt = guide is null
            ? "sin cargar"
            : guide.LoadedAt.ToString("yyyy-MM-dd HH:mm:ss UTC", CultureInfo.InvariantCulture);
        Dictionary<string, string> matches = saved is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : saved.Matches.ToDictionary(
                match => match.StreamUrl,
                match => match.EpgChannelId,
                StringComparer.Ordinal);
        var matchedExamples = new List<(Channel Channel, string EpgChannelId)>();
        var unmatchedExamples = new List<Channel>();
        var conflictExamples = new List<(Channel Channel, string TvgIdChannelId, string TitleChannelId)>();
        var resolveCache = new Dictionary<string, (string? EpgChannelId, (string TvgIdChannelId, string TitleChannelId)? Conflict)>(StringComparer.Ordinal);
        int liveCount = 0;
        int matchedCount = 0;
        int conflictCount = 0;
        foreach (PlaylistEntry entry in catalog.Playlist.Entries)
        {
            if (entry.Kind is not LibraryContentKind.Live)
            {
                continue;
            }

            liveCount++;
            Channel channel = ToChannel(entry);
            string cacheKey = $"{channel.Title}|{channel.TvgId}|{channel.LogoUrl}";
            if (!resolveCache.TryGetValue(cacheKey, out (string? EpgChannelId, (string TvgIdChannelId, string TitleChannelId)? Conflict) resolved))
            {
                resolved = guide is null ? (null, null) : ResolveEpgMatch(guide, channel);
                resolveCache[cacheKey] = resolved;
            }

            // Con matching reutilizado manda el guardado; el cálculo
            // solo aporta los conflictos del diagnóstico.
            string? epgChannelId = saved is null
                ? resolved.EpgChannelId
                : matches.GetValueOrDefault(channel.StreamUrl.AbsoluteUri);
            if (epgChannelId is null)
            {
                if (unmatchedExamples.Count < 50)
                {
                    unmatchedExamples.Add(channel);
                }
            }
            else
            {
                matchedCount++;
                if (saved is null)
                {
                    matches[channel.StreamUrl.AbsoluteUri] = epgChannelId;
                }

                if (matchedExamples.Count < 10)
                {
                    matchedExamples.Add((channel, epgChannelId));
                }
            }

            if (resolved.Conflict is { } conflict)
            {
                conflictCount++;
                if (conflictExamples.Count < 20)
                {
                    conflictExamples.Add((channel, conflict.TvgIdChannelId, conflict.TitleChannelId));
                }
            }
        }

        var report = new StringBuilder();
        report.AppendLine("Registro EPG — Ami IPTV");
        report.Append("Fecha: ").AppendLine(now.ToString("yyyy-MM-dd HH:mm:ss UTC", CultureInfo.InvariantCulture));
        report.Append("Lista: ").AppendLine(active.Name);
        report.Append("EPG host: ").AppendLine(epgHost);
        report.Append("Guía cargada: ").AppendLine(loadedAt);
        report.Append("Canales con EPG: ").AppendLine(epgChannelCount.ToString(CultureInfo.InvariantCulture));
        report.Append("Canales en directo de la lista: ").AppendLine(liveCount.ToString(CultureInfo.InvariantCulture));
        report.Append("Con match: ").AppendLine(matchedCount.ToString(CultureInfo.InvariantCulture));
        report.Append("Sin match: ").AppendLine((liveCount - matchedCount).ToString(CultureInfo.InvariantCulture));
        report.Append("Conflictos tvg-id vs título: ").AppendLine(conflictCount.ToString(CultureInfo.InvariantCulture));
        report.AppendLine();
        report.AppendLine("Ejemplos con match (título | tvg-id | slug | canal EPG):");
        foreach ((Channel channel, string epgChannelId) in matchedExamples)
        {
            report.Append("- ").Append(channel.Title).Append(" | ").Append(channel.TvgId ?? "-")
                .Append(" | ").Append(SlugKey(channel.Title)).Append(" | ").AppendLine(epgChannelId);
        }

        report.AppendLine();
        report.AppendLine("Sin match (máx. 50) (título | tvg-id | slug):");
        foreach (Channel channel in unmatchedExamples)
        {
            report.Append("- ").Append(channel.Title).Append(" | ").Append(channel.TvgId ?? "-")
                .Append(" | ").AppendLine(SlugKey(channel.Title));
        }

        report.AppendLine();
        report.AppendLine("Conflictos (máx. 20) (título | tvg-id | canal EPG del tvg-id | canal EPG del título):");
        foreach ((Channel channel, string tvgIdChannelId, string titleChannelId) in conflictExamples)
        {
            report.Append("- ").Append(channel.Title).Append(" | ").Append(channel.TvgId ?? "-")
                .Append(" | ").Append(tvgIdChannelId).Append(" | ").AppendLine(titleChannelId);
        }

        return new EpgMatchingResult(matches, report.ToString(), matchedCount, conflictCount);
    }

    // Programas de un canal usando el matching persistido cuando vale
    // para esta guía (mismos ids de canal y misma fuente, pauta 71);
    // si no, el matching completo (directo + slug).
    public IReadOnlyList<EpgProgramme> FindProgrammesFor(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        if (_epgMatches is not null
            && string.Equals(_epgMatchesChannelIdsHash, ChannelIdsHashOf(guide), StringComparison.Ordinal)
            && string.Equals(_epgMatchesSourceHash, guide.SourceHash, StringComparison.Ordinal)
            && _epgMatches.TryGetValue(channel.StreamUrl.AbsoluteUri, out string? epgChannelId)
            && guide.HasChannel(epgChannelId))
        {
            return guide.GetProgrammes(epgChannelId);
        }

        return FindProgrammes(guide, channel);
    }

    // Reaplica favorito y EPG a un item creado en segundo plano justo
    // antes de mostrarlo: entre la consulta y el append, el
    // enriquecimiento o un toggle de favorito pueden haber terminado
    // y el item no estaba aún en CreatedItems() para recibirlos.
    public void RefreshCreatedItemState(ChannelItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.IsFavourite = _favouriteUrls.Contains(item.Channel.StreamUrl.AbsoluteUri);
        ApplyEpgToItem(item);
        if (item.Variants is not null)
        {
            foreach (ChannelItemViewModel variant in item.Variants)
            {
                variant.IsFavourite = _favouriteUrls.Contains(variant.Channel.StreamUrl.AbsoluteUri);
                ApplyEpgToItem(variant);
            }
        }
    }

    private static void ClearProgramme(ChannelItemViewModel item)
    {
        item.CurrentProgrammeTitle = null;
        item.EpgProgress = 0;
        item.HasEpgProgramme = false;
        item.EpgIconUrl = null;
        item.CurrentProgrammeStart = null;
        item.CurrentProgrammeEnd = null;
        item.CurrentProgrammeDescription = null;
    }

    private void ApplyEpgToItem(ChannelItemViewModel item)
    {
        if (!_epgResolved)
        {
            ClearProgramme(item);
            item.EpgStatusText = null;
            item.ShowEpgStatus = false;
            return;
        }

        if (_epgGuide is null)
        {
            ClearProgramme(item);
            item.EpgStatusText = "Sin EPG — configúrala en «Mis listas».";
            item.ShowEpgStatus = true;
            return;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        EpgProgramme? programme = FindProgrammesFor(_epgGuide, item.Channel)
            .FirstOrDefault(candidate => candidate.IsLiveAt(now));
        if (programme is null)
        {
            ClearProgramme(item);
            item.EpgStatusText = "EPG no disponible para este canal.";
            item.ShowEpgStatus = true;
            return;
        }

        item.CurrentProgrammeTitle = programme.Title;
        item.EpgProgress = programme.ProgressAt(now) ?? 0;
        item.HasEpgProgramme = true;
        item.EpgIconUrl = programme.IconUrl;
        item.EpgStatusText = null;
        item.ShowEpgStatus = false;
        item.CurrentProgrammeStart = programme.Start;
        item.CurrentProgrammeEnd = programme.End;
        item.CurrentProgrammeDescription = programme.Description;
    }

    // Matching canal ↔ EPG, compartido con la Guía: primero por tvg-id
    // (exacto o slug por tokens); si no hay tvg-id o no casa, por título
    // y por el id EPG del tvg-logo; si tvg-id y título casan con canales
    // distintos, gana el título (hay tvg-ids erróneos en la lista).
    public static EpgProgramme? FindCurrentProgramme(EpgGuide guide, Channel channel, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        IReadOnlyList<EpgProgramme> programmes = FindProgrammes(guide, channel);
        return programmes.FirstOrDefault(programme => programme.IsLiveAt(now));
    }

    public static IReadOnlyList<EpgProgramme> FindProgrammes(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        string? epgChannelId = FindEpgChannelId(guide, channel);
        return epgChannelId is null ? [] : guide.GetProgrammes(epgChannelId);
    }

    // Id del canal EPG que casa con un canal de la lista, o null si no hay
    // match. Se usa también para persistir el matching en local.
    // Orden: 1) por tvg-id (exacto o slug por tokens); 2) si el canal no
    // tiene tvg-id, o su tvg-id no casa con ningún canal EPG, por título
    // (exacto o slug, y solo después prefijo) y por el id EPG del nombre
    // del fichero del tvg-logo ("LA1.es.png"). El tvg-id está vacío en la
    // inmensa mayoría de la lista, así que el fallback por título/logo
    // es imprescindible. Si el tvg-id casa con un canal EPG y el título
    // con otro distinto (hay tvg-ids erróneos en la lista), gana el
    // título. Todo con índices O(1)/log n por guía (pauta 71): antes el
    // título escaneaba linealmente los canales EPG por cada canal único.
    public static string? FindEpgChannelId(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        return ResolveEpgMatch(guide, channel).EpgChannelId;
    }

    // Conflicto tvg-id vs título: ambos casan, con canales EPG distintos.
    // Se deja constancia en el registro de diagnóstico; el título gana.
    public static (string TvgIdChannelId, string TitleChannelId)? FindTvgIdConflict(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        return ResolveEpgMatch(guide, channel).Conflict;
    }

    // Match y conflicto en un solo cálculo, para que la pasada de
    // matching+diagnóstico no repita el trabajo (pauta 71).
    private static (string? EpgChannelId, (string TvgIdChannelId, string TitleChannelId)? Conflict) ResolveEpgMatch(
        EpgGuide guide,
        Channel channel)
    {
        string? tvgIdChannelId = FindTvgIdChannelId(guide, channel);
        string? titleChannelId = FindTitleChannelId(guide, channel);
        if (tvgIdChannelId is not null && titleChannelId is not null && tvgIdChannelId != titleChannelId)
        {
            return (titleChannelId, (tvgIdChannelId, titleChannelId));
        }

        return (tvgIdChannelId ?? titleChannelId ?? FindLogoChannelId(guide, channel), null);
    }

    // Canal EPG que casa con el tvg-id del canal (exacto o slug por
    // tokens), o null si no tiene tvg-id o no casa con ninguno.
    public static string? FindTvgIdChannelId(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        string? tvgId = NormalizeKey(channel.TvgId);
        if (!string.IsNullOrWhiteSpace(tvgId) && guide.HasChannel(tvgId))
        {
            return tvgId;
        }

        EpgChannelIndex index = ChannelIndexes.GetValue(guide, static guide => new EpgChannelIndex(guide));
        string slug = StripQualitySuffix(SlugKey(channel.TvgId));
        return !string.IsNullOrWhiteSpace(slug) && index.BySlug.TryGetValue(slug, out string? channelId)
            ? channelId
            : null;
    }

    // Canal EPG que casa con el título del canal, o null si no casa con
    // ninguno. Orden (pauta 71): exacto O(1), slug O(1) y solo después
    // prefijo, también con índice: la clave EPG que es prefijo del
    // título (la más larga) probando prefijos contra el diccionario, y
    // la clave que empieza por el título con búsqueda binaria sobre
    // las claves ordenadas. Nada de escanear los canales EPG por canal.
    public static string? FindTitleChannelId(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        string? title = NormalizeKey(channel.Title);
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        if (guide.HasChannel(title))
        {
            return title;
        }

        EpgChannelIndex index = ChannelIndexes.GetValue(guide, static guide => new EpgChannelIndex(guide));
        string slug = StripQualitySuffix(SlugKey(channel.Title));
        if (!string.IsNullOrWhiteSpace(slug)
            && index.BySlug.TryGetValue(slug, out string? slugChannelId))
        {
            return slugChannelId;
        }

        for (int length = title.Length - 1; length >= 3; length--)
        {
            string prefix = title[..length];
            if (guide.HasChannel(prefix))
            {
                return prefix;
            }
        }

        if (title.Length >= 3)
        {
            int position = index.SortedKeys.BinarySearch(title, StringComparer.Ordinal);
            if (position < 0)
            {
                position = ~position;
            }

            if (position < index.SortedKeys.Count
                && index.SortedKeys[position].StartsWith(title, StringComparison.Ordinal))
            {
                return index.SortedKeys[position];
            }
        }

        return null;
    }

    // Canal EPG que casa con el id extraído del nombre del fichero del
    // tvg-logo ("https://static.epg.best/es/LA1.es.png" -> "la1.es"), o
    // null si el logo no sigue ese patrón o no está en la guía.
    public static string? FindLogoChannelId(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        string? logoId = ExtractEpgIdFromLogo(channel.LogoUrl);
        if (string.IsNullOrWhiteSpace(logoId))
        {
            return null;
        }

        // logoId no es blanco aquí, así que NormalizeKey no devuelve
        // null; aun así se comprueba en vez de forzar con «!».
        string? normalized = NormalizeKey(logoId);
        return normalized is not null && guide.HasChannel(normalized) ? normalized : null;
    }

    // Id EPG del nombre del fichero del logo cuando termina en ".es.<ext>"
    // ("LA1.es.png" -> "LA1.es", "Antena3.es.png" -> "Antena3.es"). Otros
    // logos (picons, tv-logos de GitHub...) no llevan el id y devuelven null.
    public static string? ExtractEpgIdFromLogo(string? logoUrl)
    {
        if (string.IsNullOrWhiteSpace(logoUrl)
            || !Uri.TryCreate(logoUrl.Trim(), UriKind.Absolute, out Uri? uri)
            || uri.Segments.Length == 0)
        {
            return null;
        }

        string fileName = uri.Segments[^1];
        int lastDot = fileName.LastIndexOf('.');
        if (lastDot <= 0)
        {
            return null;
        }

        string withoutExtension = fileName[..lastDot];
        return withoutExtension.EndsWith(".es", StringComparison.OrdinalIgnoreCase) ? withoutExtension : null;
    }

    private static readonly ConditionalWeakTable<EpgGuide, EpgChannelIndex> ChannelIndexes = new();

    // Índices de canales EPG calculados una vez por guía (pauta 71):
    // slug -> id (la clave es el slug del id sin el sufijo de calidad,
    // "antena3hd" y "antena3" apuntan al mismo canal) y las claves
    // ordenadas para el prefijo por búsqueda binaria.
    private sealed class EpgChannelIndex
    {
        public EpgChannelIndex(EpgGuide guide)
        {
            ArgumentNullException.ThrowIfNull(guide);
            var bySlug = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string key in guide.ProgrammesByChannel.Keys)
            {
                string slug = StripQualitySuffix(SlugKey(key));
                if (!string.IsNullOrWhiteSpace(slug))
                {
                    bySlug.TryAdd(slug, key);
                }
            }

            BySlug = bySlug;
            SortedKeys = guide.ProgrammesByChannel.Keys
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToList();
        }

        public Dictionary<string, string> BySlug { get; }

        public List<string> SortedKeys { get; }
    }

    // Quita un sufijo de calidad pegado al final del slug ("antena3hd" ->
    // "antena3", "amclivingfhd" -> "amcliving"). Se mira el sufijo más
    // largo primero. El slug por tokens ya quita la calidad cuando viene
    // como token aparte ("Antena 3 HD ES"); esto cubre la que viene pegada
    // al id ("Antena3HD.es").
    private static string StripQualitySuffix(string slug)
    {
        foreach (string suffix in new[] { "fhd", "uhd", "hevc", "4k", "hd", "sd" })
        {
            if (slug.Length > suffix.Length && slug.EndsWith(suffix, StringComparison.Ordinal))
            {
                return slug[..^suffix.Length];
            }
        }

        return slug;
    }

    private static readonly string[] QualityTokens = ["hd", "fhd", "uhd", "4k", "sd", "hevc"];

    private static string? NormalizeKey(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    // Slug por tokens: "La 1 ES" -> "la1"; "TVE LA 1 ES" -> "la1";
    // "Antena 3 HD ES" -> "antena3"; "ES - AMC Living" -> "amcliving";
    // "Antena3.es" -> "antena3"; "7 Región de Murcia.es" ->
    // "7regiondemurcia". Se quitan las tildes (FormD), se parte en tokens
    // por todo lo que no sea letra o dígito, se elimina el token "es" en
    // cualquier posición, los tokens de calidad en cualquier posición y el
    // token inicial "tve". El token "tv" NO se elimina: "ES - Aragón TV"
    // debe dar "aragontv" para casar con "AragonTV.es".
    private static string SlugKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string normalized = value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var letters = new StringBuilder(normalized.Length);
        foreach (char character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                letters.Append(character);
            }
        }

        var tokens = new List<string>();
        var token = new StringBuilder();
        foreach (char character in letters.ToString())
        {
            if (char.IsLetterOrDigit(character))
            {
                token.Append(character);
            }
            else if (token.Length > 0)
            {
                tokens.Add(token.ToString());
                token.Clear();
            }
        }

        if (token.Length > 0)
        {
            tokens.Add(token.ToString());
        }

        var slug = new StringBuilder();
        for (int i = 0; i < tokens.Count; i++)
        {
            string current = tokens[i];
            if (current == "es" || QualityTokens.Contains(current) || (i == 0 && current == "tve"))
            {
                continue;
            }

            slug.Append(current);
        }

        return slug.ToString();
    }

    // Texto de la ficha del canal, sin depender de la UI: se puede probar.
    public static (string Title, string Message) BuildChannelInfo(ChannelItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.HasEpgProgramme || string.IsNullOrWhiteSpace(item.CurrentProgrammeTitle))
        {
            return (item.Title, "EPG no disponible.");
        }

        string time = item.CurrentProgrammeStart is not null && item.CurrentProgrammeEnd is not null
            ? $"{item.CurrentProgrammeStart:HH:mm} - {item.CurrentProgrammeEnd:HH:mm}"
            : string.Empty;
        string message = string.IsNullOrWhiteSpace(item.CurrentProgrammeDescription)
            ? $"{item.CurrentProgrammeTitle}\n{time}"
            : $"{item.CurrentProgrammeTitle}\n{time}\n\n{item.CurrentProgrammeDescription}";
        return (item.Title, message);
    }

    [RelayCommand]
    private async Task ShowChannelInfoAsync(ChannelItemViewModel item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        try
        {
            // Las películas no muestran el popup de EPG: abren su ficha.
            if (item.Channel.Kind is DomainContentKind.Movie)
            {
                await Shell.Current.GoToAsync(MovieDetailViewModel.MovieDetailRoute(item));
                return;
            }

            (string title, string message) = BuildChannelInfo(item);
            bool play = await Shell.Current.DisplayAlertAsync(title, message, "Reproducir", "Cerrar");
            if (play)
            {
                await SelectChannelAsync(item, cancellationToken);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo mostrar la información del canal.";
            LogShowInfoFailed(ex);
        }
    }

    [RelayCommand]
    private async Task PlayInlineAsync(ChannelItemViewModel item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        try
        {
            ChannelItemViewModel? toPlay = await ResolveVariantAsync(item, cancellationToken);
            if (toPlay is null)
            {
                return;
            }

            _logService.LogInfo("Reproducción", $"Reproducir canal en línea: {toPlay.Title}.");
            _playbackCoordinator.Play(PlaybackTarget.Inline, toPlay);
            ErrorMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = PlayerViewModel.PlaybackErrorMessage;
            _notificationService.Notify(
                NotificationLevel.Error,
                $"No se pudo reproducir el canal «{item.Title}».");
            LogPlayChannelFailed(ex);
            _logService.LogError("Reproducción", $"No se pudo reproducir el canal en línea: {item.Title}.", ex);
        }
    }

    // Fallo del reproductor en línea (MediaFailed en HomePage): el
    // mismo mensaje en español que a pantalla completa y el error
    // apuntado en «Notificaciones» (pauta 73).
    public void ReportInlinePlaybackFailure()
    {
        ErrorMessage = PlayerViewModel.PlaybackErrorMessage;
        string? title = InlineChannel?.Title;
        _notificationService.Notify(
            NotificationLevel.Error,
            title is null
                ? "No se pudo reproducir el canal."
                : $"No se pudo reproducir el canal «{title}».");
    }

    // Pausa del ciclo de vida (HomePage.OnDisappearing): el canal se
    // conserva para reanudarlo al volver a Inicio.
    public void PauseInline() => _playbackCoordinator.Pause(PlaybackTarget.Inline);

    // Los controles nativos del reproductor en línea han cambiado su
    // playWhenReady (pauta 55): se sincroniza el coordinador.
    public void ReportInlineNativePlaybackState(bool playWhenReady) =>
        _playbackCoordinator.ReportNativePlaybackState(PlaybackTarget.Inline, playWhenReady);

    // Reanudación del ciclo de vida (HomePage.OnAppearing).
    public bool ResumeInline()
    {
        if (_playbackCoordinator.CurrentChannel is null)
        {
            return false;
        }

        if (_playbackCoordinator.IsPlaying && _playbackCoordinator.ActiveTarget == PlaybackTarget.Inline)
        {
            return false;
        }

        _playbackCoordinator.ResumePlayback(PlaybackTarget.Inline);
        return true;
    }

    // Aplica el estado del coordinador al reproductor en línea
    // (pautas 52 y 55): un solo reproductor suena a la vez, la pausa
    // para el audio de verdad y la fuente es la URL como string.
    private void OnPlaybackChanged(object? sender, EventArgs e)
    {
        if (_playbackCoordinator.IsPlaying && _playbackCoordinator.CurrentChannel is not null)
        {
            ErrorMessage = null;
        }

        InlineIsPlaying = _playbackCoordinator.IsPlaying
            && _playbackCoordinator.ActiveTarget == PlaybackTarget.Inline;

        if (_playbackCoordinator.ActiveTarget != PlaybackTarget.Inline)
        {
            InlineSource = null;
            InlineChannel = null;
            InlineNowPlaying = null;
            return;
        }

        if (!_playbackCoordinator.IsPlaying)
        {
            return;
        }

        ChannelItemViewModel? channel = _playbackCoordinator.CurrentChannel;
        if (channel is null)
        {
            return;
        }

        if (InlineChannel != channel || InlineSource is null)
        {
            InlineChannel = channel;
            InlineSource = channel.Channel.StreamUrl.AbsoluteUri;
            InlineNowPlaying = channel.Title;
        }

        ErrorMessage = null;
    }

    [RelayCommand]
    private void SetFavouriteKind(DomainContentKind kind) => FavouriteKind = kind;

    [RelayCommand]
    private async Task SelectGroupNameAsync(string groupName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SelectedGroupName = groupName;
        await WaitForPendingFilterAsync();
    }

    private void BeginBusy()
    {
        _busyCount++;
        IsBusy = true;
    }

    private void EndBusy()
    {
        _busyCount = Math.Max(0, _busyCount - 1);
        IsBusy = _busyCount > 0;
    }

    public Task WhenFilterAppliedAsync() => WaitForPendingFilterAsync();

    private async Task WaitForPendingFilterAsync()
    {
        Task pending;
        do
        {
            pending = _pendingFilterTask;
            try
            {
                await pending;
            }
            catch (Exception ex)
            {
                // El rebuild ya loguea su fallo; esperar el filtro
                // nunca debe relanzarlo a quien entra en una sección.
                LogFilterFailed(ex);
            }
        }
        while (!ReferenceEquals(pending, _pendingFilterTask));
    }

    private void ScheduleApplyFilter(FilterApplyMode mode) =>
        _ = SafeFireAndForget.RunAsync(ApplyFilterAsync(mode), _logger);

    // Aplica el filtro consultando la primera ventana al catálogo
    // (pauta 70): IsBusy se activa en el acto, se cede el hilo para
    // que el spinner se pinte, la consulta corre fuera del hilo de UI
    // y solo se crean los items de la ventana (20 + 20). Si llega otro
    // cambio mientras se calcula, el resultado viejo se descarta por
    // secuencia. Si la firma no ha cambiado, no se reconstruye.
    [RelayCommand]
    private Task ApplyFilterAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ApplyFilterAsync(FilterApplyMode.SkipIfUnchanged);
    }

    private Task ApplyFilterAsync(FilterApplyMode mode)
    {
        if (_suppressFilterApply)
        {
            return Task.CompletedTask;
        }

        FilterSignature signature = BuildFilterSignature();
        if (mode == FilterApplyMode.SkipIfUnchanged
            && signature == _lastAppliedSignature
            && _pendingFilterTask.IsCompleted)
        {
            return Task.CompletedTask;
        }

        int sequence = ++_filterSequence;
        BeginBusy();
        Task task = RebuildVisibleChannelsAsync(sequence, signature);
        _pendingFilterTask = task;
        return task;
    }

    private async Task RebuildVisibleChannelsAsync(int sequence, FilterSignature signature)
    {
        try
        {
            await Task.Yield();
            long queryStarted = _timeProvider.GetTimestamp();
            (List<ChannelItemViewModel> items, int total) = await Task.Run(
                () => QueryWindow(
                    signature.EffectiveKind,
                    signature.SelectedGroup,
                    signature.SearchText,
                    signature.ShowFavouritesOnly,
                    skip: 0,
                    take: WindowSize,
                    PlaylistSortOrder.PlaylistOrder,
                    ungrouped: false));
            if (sequence != _filterSequence)
            {
                return;
            }

            _logService.LogInfo("Tiempos", $"Ventana del filtro creada ({items.Count} items de {total}) en {ElapsedMilliseconds(queryStarted)} ms.");
            _lastAppliedSignature = signature;
            _visibleTotal = total;
            _nextSkip = items.Count;
            VisibleChannels.Clear();
            foreach (ChannelItemViewModel item in items)
            {
                RefreshCreatedItemState(item);
                VisibleChannels.Add(item);
            }
        }
        catch (Exception ex)
        {
            // Un fallo del refiltro no puede dejar el spinner pegado
            // ni bloquear el reintento con la misma firma: se loguea,
            // se olvida la firma aplicada y no se relanza, para no
            // enmascarar el resultado de quien esperaba el filtro.
            if (sequence == _filterSequence)
            {
                _lastAppliedSignature = null;
            }

            LogFilterFailed(ex);
            _logService.LogWarning("Lista", "No se pudo aplicar el filtro de canales.", ex);
        }
        finally
        {
            EndBusy();
        }
    }

    private FilterSignature BuildFilterSignature() => new(
        FilterKind,
        ShowFavouritesOnly,
        FavouriteKind,
        SelectedGroup,
        SearchText,
        _hideSeparators,
        _groupChannels,
        _hideAdultContent,
        _channelsVersion,
        _favouritesVersion);

    // Siguiente ventana de 40 elementos al hacer scroll
    // (CollectionView: RemainingItemsThresholdReachedCommand): se
    // consulta al catálogo fuera del hilo de UI y solo se crean esos
    // items (pauta 70). Sin spinner de página: la lista ya se ve y el
    // scroll sigue respondiendo. No-op cuando ya está todo o hay una
    // ventana en curso.
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_loadingMore || _nextSkip >= _visibleTotal)
        {
            return;
        }

        FilterSignature signature = BuildFilterSignature();
        int skip = _nextSkip;
        _loadingMore = true;
        try
        {
            (List<ChannelItemViewModel> items, int total) = await Task.Run(
                () => QueryWindow(
                    signature.EffectiveKind,
                    signature.SelectedGroup,
                    signature.SearchText,
                    signature.ShowFavouritesOnly,
                    skip,
                    WindowSize,
                    PlaylistSortOrder.PlaylistOrder,
                    ungrouped: false));
            if (signature != BuildFilterSignature() || skip != _nextSkip)
            {
                // El filtro cambió mientras se consultaba: esta ventana
                // ya no es la siguiente de la lista visible.
                return;
            }

            _visibleTotal = total;
            foreach (ChannelItemViewModel item in items)
            {
                RefreshCreatedItemState(item);
                VisibleChannels.Add(item);
            }

            _nextSkip = skip + items.Count;
        }
        finally
        {
            _loadingMore = false;
        }
    }

    // Relee los ajustes de visualización y, si cambiaron, reconstruye
    // el catálogo con las opciones nuevas (la librería aplica
    // agrupación, separadores y adultos), los grupos, la ventana
    // visible y los carruseles. Lo llaman la entrada en cada sección
    // y la Guía/Cine/Series antes de consultar sus ventanas.
    public async Task EnsureDisplaySettingsAsync(CancellationToken cancellationToken)
    {
        if (await RefreshDisplaySettingsAsync(cancellationToken))
        {
            ScheduleHomeCarousels(_timeProvider.GetTimestamp());
        }
    }

    private async Task<bool> ReadDisplaySettingsAsync(CancellationToken cancellationToken)
    {
        bool hideSeparators = await _appSettingsStore.GetHideSeparatorsAsync(cancellationToken);
        bool groupChannels = await _appSettingsStore.GetGroupChannelsAsync(cancellationToken);
        bool hideAdultContent = await _appSettingsStore.GetHideAdultContentAsync(cancellationToken);
        bool changed = hideSeparators != _hideSeparators
            || groupChannels != _groupChannels
            || hideAdultContent != _hideAdultContent;
        if (hideAdultContent != _hideAdultContent)
        {
            _logService.LogInfo("Lista", hideAdultContent ? "Filtro de adultos activado." : "Filtro de adultos desactivado.");
        }

        _hideSeparators = hideSeparators;
        _groupChannels = groupChannels;
        _hideAdultContent = hideAdultContent;
        return changed;
    }

    private async Task<bool> RefreshDisplaySettingsAsync(CancellationToken cancellationToken)
    {
        bool changed = await ReadDisplaySettingsAsync(cancellationToken);
        if (!changed)
        {
            await ApplyFilterAsync(FilterApplyMode.SkipIfUnchanged);
            return false;
        }

        if (_catalog is not null && _catalog.Options != CatalogOptions)
        {
            _catalog = new PlaylistCatalog(_catalog.Playlist, CatalogOptions, _catalog.LoadedAt);
            _ungroupedCatalog = null;
            _channelsVersion++;
        }

        RebuildGroupNames();
        if (!GroupNames.Contains(SelectedGroupName))
        {
            SelectedGroupName = AllGroupsLabel;
        }

        await ApplyFilterAsync(FilterApplyMode.Force);
        return true;
    }

    private async Task SelectChannelAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (_navigatingToPlayer)
        {
            return;
        }

        _navigatingToPlayer = true;
        try
        {
            ChannelItemViewModel? toPlay = await ResolveVariantAsync(channel, cancellationToken);
            if (toPlay is null)
            {
                return;
            }

            await _playerViewModel.PlayChannelAsync(toPlay, cancellationToken);
            await _historyStore.AddAsync(toPlay.Channel.StreamUrl, cancellationToken);
            await Shell.Current.GoToAsync("PlayerPage");
            ErrorMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = PlayerViewModel.PlaybackErrorMessage;
            _notificationService.Notify(
                NotificationLevel.Error,
                $"No se pudo reproducir el canal «{channel.Title}».");
            LogPlayChannelFailed(ex);
            _logService.LogError("Reproducción", $"No se pudo reproducir el canal a pantalla completa: {channel.Title}.", ex);
        }
        finally
        {
            _navigatingToPlayer = false;
        }
    }

    // Con más de una variante, el usuario elige cuál reproducir por su
    // etiqueta única; con una sola, directo; si cancela, nada.
    private async Task<ChannelItemViewModel?> ResolveVariantAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        // Pauta 78: el selector de variantes es solo de canales en
        // directo; películas y episodios se reproducen directos.
        if (!channel.IsLive || channel.Variants is not { Count: > 1 } variants)
        {
            return channel;
        }

        IReadOnlyList<string> labels = channel.VariantLabels
            ?? variants
                .Select(item => item.Title)
                .ToList();
        int? chosen = await _variantPicker.PickVariantAsync(labels, cancellationToken);
        return chosen is { } index && index >= 0 && index < variants.Count
            ? variants[index]
            : null;
    }

    [RelayCommand]
    private async Task ToggleFavouriteAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        try
        {
            if (channel.IsFavourite)
            {
                await _favouriteStore.RemoveAsync(channel.Channel.StreamUrl, cancellationToken);
                channel.IsFavourite = false;
                _favouriteUrls.Remove(channel.Channel.StreamUrl.AbsoluteUri);
            }
            else
            {
                await _favouriteStore.AddAsync(channel.Channel.StreamUrl, cancellationToken);
                channel.IsFavourite = true;
                _favouriteUrls.Add(channel.Channel.StreamUrl.AbsoluteUri);
            }

            _favouritesVersion++;
            if (ShowFavouritesOnly)
            {
                await ApplyFilterAsync(FilterApplyMode.Force);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo actualizar el favorito.";
            LogToggleFavouriteFailed(ex);
        }
    }

    [RelayCommand]
    private async Task PlayInlineFullscreenAsync(CancellationToken cancellationToken)
    {
        if (InlineChannel is null)
        {
            return;
        }

        await SelectChannelAsync(InlineChannel, cancellationToken);
    }

    [RelayCommand]
    private async Task GoToChannelsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Shell.Current.GoToAsync("//ChannelsPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo abrir la página de canales.";
            LogNavigateFailed(ex);
        }
    }

    [RelayCommand]
    private async Task GoToMoviesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Shell.Current.GoToAsync("//MoviesPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo abrir la página de películas.";
            LogNavigateFailed(ex);
        }
    }

    [RelayCommand]
    private async Task GoToMoviesAllAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Shell.Current.GoToAsync("MoviesAllPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo abrir la lista de películas.";
            LogNavigateFailed(ex);
        }
    }

    [RelayCommand]
    private async Task GoToSeriesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Shell.Current.GoToAsync("//SeriesPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo abrir la página de series.";
            LogNavigateFailed(ex);
        }
    }

    // Ruta al detalle de una serie, con su clave como parámetro. La
    // ruta va por nombre, nunca por tipo de página: los ViewModels se
    // compilan enlazados en el proyecto de tests.
    public static string SeriesDetailRoute(string seriesKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seriesKey);
        return $"SeriesDetailPage?series={Uri.EscapeDataString(seriesKey)}";
    }

    private static async Task NavigateToSeriesDetailAsync(string seriesKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Shell.Current.GoToAsync(SeriesDetailRoute(seriesKey));
    }

    [RelayCommand]
    private async Task GoToAddPlaylistAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Shell.Current.GoToAsync("AddPlaylistPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo abrir la página para añadir la lista.";
            LogNavigateToAddPlaylistFailed(ex);
        }
    }

    partial void OnSearchTextChanged(string value) => ScheduleApplyFilter(FilterApplyMode.SkipIfUnchanged);

    partial void OnSelectedChannelChanged(ChannelItemViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        SelectedChannel = null;
        _ = SafeFireAndForget.RunAsync(
            SelectChannelAsync(value, CancellationToken.None),
            _logger,
            _ => ErrorMessage = PlayerViewModel.PlaybackErrorMessage);
    }

    partial void OnSelectedSeriesGroupChanged(SeriesItem? value)
    {
        if (value is null)
        {
            return;
        }

        SelectedSeriesGroup = null;
        _ = SafeFireAndForget.RunAsync(
            NavigateToSeriesDetailAsync(value.Key, CancellationToken.None),
            _logger,
            _ => ErrorMessage = "No se pudo abrir la serie.");
    }

    partial void OnSelectedGroupChanged(string? value)
    {
        string name = value ?? AllGroupsLabel;
        if (name != SelectedGroupName)
        {
            SelectedGroupName = name;
        }

        ScheduleApplyFilter(FilterApplyMode.SkipIfUnchanged);
    }

    partial void OnSelectedGroupNameChanged(string value)
    {
        string? group = string.IsNullOrWhiteSpace(value) || value == AllGroupsLabel ? null : value;
        if (group != SelectedGroup)
        {
            SelectedGroup = group;
        }
    }

    partial void OnShowFavouritesOnlyChanged(bool value) => ScheduleApplyFilter(FilterApplyMode.SkipIfUnchanged);

    partial void OnFilterKindChanged(DomainContentKind? value) => ScheduleApplyFilter(FilterApplyMode.SkipIfUnchanged);

    partial void OnFavouriteKindChanged(DomainContentKind? value) => ScheduleApplyFilter(FilterApplyMode.SkipIfUnchanged);

    partial void OnInlineChannelChanged(ChannelItemViewModel? value)
    {
        OnPropertyChanged(nameof(HasInlineChannel));
        OnPropertyChanged(nameof(HasNoInlineChannel));
    }

    // Firma del filtro aplicado: todo lo que determina la ventana visible.
    private sealed record FilterSignature(
        DomainContentKind? FilterKind,
        bool ShowFavouritesOnly,
        DomainContentKind? FavouriteKind,
        string? SelectedGroup,
        string SearchText,
        bool HideSeparators,
        bool GroupChannels,
        bool HideAdultContent,
        int ChannelsVersion,
        int FavouritesVersion)
    {
        // En Favoritos manda el submenú (canales/películas/series); en
        // el resto, el tipo de la sección.
        public DomainContentKind? EffectiveKind => ShowFavouritesOnly ? FavouriteKind : FilterKind;
    }

    private enum FilterApplyMode
    {
        SkipIfUnchanged,
        Force,
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the active playlist.")]
    private partial void LogLoadFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to play the selected channel.")]
    private partial void LogPlayChannelFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to toggle the favourite flag.")]
    private partial void LogToggleFavouriteFailed(Exception exception);

    [LoggerMessage(EventId = 4, Level = LogLevel.Error, Message = "Failed to navigate to the add playlist page.")]
    private partial void LogNavigateToAddPlaylistFailed(Exception exception);

    [LoggerMessage(EventId = 5, Level = LogLevel.Error, Message = "Failed to load the EPG.")]
    private partial void LogEpgFailed(Exception exception);

    [LoggerMessage(EventId = 6, Level = LogLevel.Error, Message = "Failed to show the channel information.")]
    private partial void LogShowInfoFailed(Exception exception);

    [LoggerMessage(EventId = 7, Level = LogLevel.Error, Message = "Failed to navigate to the requested page.")]
    private partial void LogNavigateFailed(Exception exception);

    [LoggerMessage(EventId = 8, Level = LogLevel.Warning, Message = "Failed to refresh the expired EPG on load: {Reason}")]
    private partial void LogEpgRefreshFailed(string reason);

    [LoggerMessage(EventId = 9, Level = LogLevel.Warning, Message = "Failed to write the EPG diagnostics file.")]
    private partial void LogEpgDiagnosticsFailed(Exception exception);

    [LoggerMessage(EventId = 10, Level = LogLevel.Warning, Message = "Failed to apply the channel filter.")]
    private partial void LogFilterFailed(Exception exception);
}
