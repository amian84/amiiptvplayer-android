using System.Collections.ObjectModel;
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
    private readonly IPlayerSettingsStore? _playerSettingsStore;
    private readonly ILogger<ChannelsViewModel> _logger;
    private readonly IEpgService _epgService;
    private readonly IEpgMatchStore _epgMatchStore;
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore;
    private readonly IChannelVariantPicker _variantPicker;
    private readonly IPlaybackCoordinator _playbackCoordinator;
    private readonly ILogService _logService;
    private readonly IPlaylistCacheStore _playlistCacheStore;
    private readonly INavigationService _navigation;
    private readonly INotificationService _notificationService;
    private readonly TimeProvider _timeProvider;

    // Matching EPG solo por tvg-id, extraído a su servicio (decisión
    // de David en la revisión de la PR #3).
    private readonly EpgMatchingService _epgMatching = new();
    private bool _initialized;

    // Carga/refresco de lista en proceso: mientras lo haya, los
    // refrescos nuevos se ignoran (regla de David); la primera carga
    // y el cambio explícito de lista (ReloadAsync) no se bloquean.
    private bool _playlistLoadInProgress;

    // Generación del catálogo: sube cada vez que el catálogo se
    // sustituye (lista nueva, refresco, ajustes) e invalida las
    // ventanas de paginación pedidas contra el catálogo anterior.
    private int _catalogueGeneration;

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

    // Ajustes del OSD (pauta 51), releídos con los de
    // visualización al entrar en cada sección: idiomas preferidos
    // de audio/subtítulos y autorreproducir al volver a Inicio
    // (desactivado por defecto: en Inicio se queda en pausa).
    private string _preferredAudioLanguage = IAppSettingsStore.DefaultPreferredAudioLanguage;
    private string _preferredSubtitleLanguage = IAppSettingsStore.DefaultPreferredSubtitleLanguage;
    private bool _autoPlayOnReturnHome = IAppSettingsStore.DefaultAutoPlayOnReturnHome;

    // Inicio está en pantalla: lo marca la página para que la
    // autorreproducción al volver (si está activada en Ajustes) se
    // aplique cuando los ajustes terminan de leerse, sin
    // autorreproducir en una vista que ya no se ve.
    private bool _homeVisible;

    // Siguiente episodio ya resuelto para el que suena en línea
    // (botón «Siguiente capítulo» y salto automático, pauta 51).
    private ChannelItemViewModel? _nextInlineEpisode;
    private int _nextInlineEpisodeForEntry = -1;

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
    private readonly List<Task> _pendingFilterTasks = [];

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
        _playerSettingsStore = dependencies.PlayerSettingsStore;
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
        _navigation = dependencies.NavigationService ?? NullNavigationService.Instance;
        NavigateToPlayerAsync = NavigateToPlayerCoreAsync;
        Osd = new PlayerOsdViewModel(_timeProvider, dependencies.UiDispatcher is { } dispatcher ? dispatcher.Dispatch : null);
        Osd.PlayPauseRequested += (_, _) => ToggleInlinePlayPause();
        Osd.StopRequested += (_, _) => StopInlineSelection();
        Osd.NextEpisodeRequested += (_, _) =>
            _ = SafeFireAndForget.RunAsync(PlayNextInlineEpisodeAsync(), _logger);
        _playbackCoordinator.PlaybackChanged += OnPlaybackChanged;
    }

    // Navegación a PlayerPage desde Canales/Inicio; sustituible en
    // tests (en ellos no hay Shell y la navegación real siempre
    // falla, así que sin esto no se puede fijar el camino con
    // éxito). Recibe la página de origen capturada al tocar.
    public Func<string?, CancellationToken, Task> NavigateToPlayerAsync { get; set; }

    private async Task NavigateToPlayerCoreAsync(string? originPage, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _navigation.GoToAsync(PlayerViewModel.PlayerRoute(originPage));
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

    // Generación vigente del catálogo, para las firmas de paginación
    // de Cine/Series/Guía.
    public int CatalogueGeneration => _catalogueGeneration;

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

    // OSD propio del reproductor en línea de Inicio (pauta 51).
    public PlayerOsdViewModel Osd { get; }

    // Idiomas preferidos de Ajustes, ligados al reproductor en
    // línea para aplicarlos al reproducir (pauta 51).
    public string PreferredAudioLanguage => _preferredAudioLanguage;

    public string PreferredSubtitleLanguage => _preferredSubtitleLanguage;

    // Número de entrada de lo que suena/seleccionado ahora, para
    // marcarlo en la barra lateral; -1 si no hay nada.
    public int CurrentPlaybackEntryNumber =>
        _playbackCoordinator.CurrentChannel?.Channel.Number ?? -1;

    // Posición a retomar en línea (pauta 51): solo VOD; en
    // directo no se busca ninguna posición.
    public TimeSpan? InlineResumePosition =>
        InlineChannel is { Channel.Kind: not DomainContentKind.Live }
            ? _playbackCoordinator.SavedPosition
            : null;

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
        if (_playlistLoadInProgress || !_pendingPlaylistRefreshTask.IsCompleted)
        {
            // Ya hay un refresco en proceso: este se ignora.
            _logService.LogInfo("Lista", "Refresco de lista ignorado: ya hay uno en proceso.");
            return;
        }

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
    // hay un refresco en proceso, el nuevo se ignora (regla de
    // David).
    public async Task<string?> RefreshPlaylistInBackgroundAsync()
    {
        if (_activePlaylist is null || _catalog is null)
        {
            await RefreshPlaylistAsync();
            return string.IsNullOrWhiteSpace(ErrorMessage) ? null : ErrorMessage;
        }

        if (_playlistLoadInProgress || !_pendingPlaylistRefreshTask.IsCompleted)
        {
            // Ya hay un refresco en proceso: este se ignora y no se
            // espera al que está en vuelo.
            _logService.LogInfo("Lista", "Refresco de lista ignorado: ya hay uno en proceso.");
            return null;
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
            ApplyHomeReturnPlayback();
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
            await YieldForSpinnerAsync();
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
        _playlistLoadInProgress = true;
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
            _playlistLoadInProgress = false;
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
        _catalogueGeneration++;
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
        _catalogueGeneration++;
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
        Result<PlaylistCatalog> result = await _playlistService.LoadSavedAsync(active, CatalogOptions, cancellationToken, active.TimeoutSeconds > 0 ? TimeSpan.FromSeconds(active.TimeoutSeconds) : null);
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
        if (!_pendingPlaylistRefreshTask.IsCompleted)
        {
            // Ya hay un refresco en proceso: este se ignora. Si era de
            // otra lista, al terminar se descarta por lista activa.
            _logService.LogInfo("Lista", "Refresco de lista en segundo plano ignorado: ya hay uno en proceso.");
            return;
        }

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
            Result<PlaylistCatalog> result = await _playlistService.LoadSavedAsync(active, CatalogOptions, CancellationToken.None, active.TimeoutSeconds > 0 ? TimeSpan.FromSeconds(active.TimeoutSeconds) : null);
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
            if (sequence != _playlistRefreshSequence
                || !string.Equals(_activePlaylist?.Id, active.Id, StringComparison.Ordinal))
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

    // Posición de lo que suena dentro de su grupo en el panel
    // lateral (decisión de David del 2027-01-01: el panel se
    // abre en el grupo desde el que se abrió, posicionado en el
    // canal o la película en reproducción). Misma consulta que
    // la ventana del panel (grupo, orden y filtro de título
    // real), pero sin crear items: solo el índice y el total.
    // -1 si no está en ese grupo (oculto por adultos, sin
    // título real o catálogo cambiado).
    public (int Index, int Total) SidebarIndexOf(ChannelItemViewModel current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (_catalog is null || current.Channel.Kind is DomainContentKind.Episode)
        {
            return (-1, 0);
        }

        DomainContentKind kind = current.Channel.Kind;
        PlaylistCatalog kindCatalog = kind is DomainContentKind.Live
            ? _catalog
            : UngroupedCatalog(_catalog);
        PlaylistQuery MakeQuery(int take) => new()
        {
            Kind = MapKind(kind),
            Group = string.IsNullOrWhiteSpace(current.Group) ? null : current.Group,
            Filter = entry => EntryTitle.HasRealTitle(entry.Title),
            Skip = 0,
            Take = take,
            SortOrder = kind is DomainContentKind.Movie
                ? PlaylistSortOrder.Title
                : PlaylistSortOrder.PlaylistOrder,
        };
        int total = kindCatalog.Query(MakeQuery(1)).TotalCount;
        if (total == 0)
        {
            return (-1, 0);
        }

        PlaylistPage page = kindCatalog.Query(MakeQuery(total));
        int index = 0;
        foreach (PlaylistItem item in page.Items)
        {
            if (item.Variants.Any(
                    variant => variant.Number == current.Channel.Number))
            {
                return (index, total);
            }

            index++;
        }

        return (-1, total);
    }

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
            PlayInlineCommand,
            PlayHomeInlineCommand)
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

        if (explicitRefresh && !_pendingEpgTask.IsCompleted)
        {
            // Ya hay un refresco de guía en proceso: este se ignora
            // (regla de David).
            _logService.LogInfo("EPG", "Refresco de guía ignorado: ya hay uno en proceso.");
            return;
        }

        // La espera tras un fallo solo bloquea la descarga: la copia
        // local se reaplica siempre al volver a la lista (decisión de
        // David), así que el enriquecimiento sigue sin descargar.
        bool downloadAllowed = explicitRefresh
            || !string.Equals(key, _epgFailureKey, StringComparison.Ordinal)
            || _timeProvider.GetUtcNow() - _epgFailureAt >= EpgFailureBackoff;
        if (!downloadAllowed)
        {
            _logService.LogInfo("EPG", $"Descarga EPG en espera tras el último fallo (clave {key[..8]}); se reaplica la copia local sin descargar.");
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
        Task task = EnrichEpgAsync(sequence, active, key, explicitRefresh, downloadAllowed, CancellationToken.None);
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
    // recarga con ReloadAsync). Es explícito: salta la espera tras
    // fallo, pero si ya hay un refresco en proceso se ignora.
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
        bool downloadAllowed,
        CancellationToken cancellationToken)
    {
        long epgStarted = _timeProvider.GetTimestamp();
        try
        {
            bool refreshFailed = false;
            bool downloadAttempted = false;
            EpgGuide? guide = await _epgService.GetCachedGuideAsync(active, cancellationToken);
            if (guide is null && downloadAllowed)
            {
                downloadAttempted = true;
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
            else if (guide is not null)
            {
                (guide, refreshFailed, downloadAttempted) = await RefreshEpgIfExpiredAsync(active, guide, downloadAllowed, cancellationToken);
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
                if (downloadAttempted)
                {
                    MarkEpgFailure(key);
                }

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
                if (downloadAttempted)
                {
                    MarkEpgFailure(key);
                }

                _logService.LogInfo("EPG", $"Sin guía EPG para la lista {active.Name}.");
            }
            else
            {
                if (refreshFailed && downloadAttempted)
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
    private async Task<(EpgGuide Guide, bool RefreshFailed, bool DownloadAttempted)> RefreshEpgIfExpiredAsync(
        SavedPlaylist active,
        EpgGuide guide,
        bool downloadAllowed,
        CancellationToken cancellationToken)
    {
        int intervalHours = await _appSettingsStore.GetEpgRefreshIntervalHoursAsync(cancellationToken);
        if (intervalHours <= 0)
        {
            intervalHours = IAppSettingsStore.DefaultEpgRefreshIntervalHours;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (guide.LoadedAt.AddHours(intervalHours) > now || !downloadAllowed)
        {
            // Vigente, o en espera tras un fallo: se sigue con la
            // copia local sin descargar (el backoff es solo de
            // descarga).
            return (guide, false, false);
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
            return (refreshed.Value, false, true);
        }

        _notificationService.Notify(
            NotificationLevel.Error,
            $"No se pudo actualizar la EPG de «{active.Name}»: {refreshed.DomainError?.Message ?? "sin detalle"} Se sigue con la guía guardada.");
        LogEpgRefreshFailed(refreshed.DomainError?.Message ?? "No se pudo refrescar la guía.");
        _logService.LogWarning("EPG", $"No se pudo refrescar la guía caducada de {active.Name}; se sigue con la copia guardada.");
        return (guide, true, true);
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
        DateTimeOffset now = _timeProvider.GetUtcNow();
        EpgMatchingService.MatchingResult result = await Task.Run(
            () => _epgMatching.BuildMatchesAndDiagnostics(
                active.Name,
                catalog.Playlist.Entries
                    .Where(entry => entry.Kind is LibraryContentKind.Live)
                    .Select(ToChannel)
                    .ToList(),
                guide,
                reuse ? saved : null,
                now),
            cancellationToken);
        if (sequence != _epgSequence)
        {
            return;
        }

        _logService.LogInfo(
            "Tiempos",
            $"Matching EPG {(reuse ? "reutilizado" : "construido")} y diagnóstico en {ElapsedMilliseconds(matchingStarted)} ms: {result.MatchedCount} canales con match por tvg-id (host {guide?.SourceHost ?? "-"}, fuente {ShortHash(guide?.SourceHash)}).");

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

    // Programas de un canal usando el matching persistido cuando vale
    // para esta guía (mismos ids de canal y misma fuente, pauta 71) y
    // coincide con el tvg-id; si no, el matching por tvg-id del
    // servicio.
    public IReadOnlyList<EpgProgramme> FindProgrammesFor(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        if (_epgMatches is not null
            && string.Equals(_epgMatchesChannelIdsHash, ChannelIdsHashOf(guide), StringComparison.Ordinal)
            && string.Equals(_epgMatchesSourceHash, guide.SourceHash, StringComparison.Ordinal)
            && _epgMatches.TryGetValue(channel.StreamUrl.AbsoluteUri, out string? epgChannelId)
            && guide.HasChannel(epgChannelId)
            && string.Equals(epgChannelId, _epgMatching.FindEpgChannelId(guide, channel), StringComparison.Ordinal))
        {
            // El matching persistido solo vale si es el que resuelve
            // el tvg-id: uno viejo por título no resucita.
            return guide.GetProgrammes(epgChannelId);
        }

        return _epgMatching.FindProgrammes(guide, channel);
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
                await _navigation.GoToAsync(MovieDetailViewModel.MovieDetailRoute(item));
                return;
            }

            (string title, string message) = BuildChannelInfo(item);
            bool play = await _navigation.DisplayAlertAsync(title, message, "Reproducir", "Cerrar");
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

    // Toque en una película o serie de los carruseles de Inicio
    // (decisión de David del 2026-12-17): se reproduce directamente
    // en el reproductor de arriba, como un canal de «Ahora TV», sin
    // abrir la ficha ni ir a pantalla completa. Una serie reproduce
    // el primer episodio de la primera temporada. En Cine/Series el
    // toque sigue abriendo la ficha (ShowChannelInfoCommand /
    // SelectedSeriesGroup) y Favoritos no cambia. El historial no
    // se guarda en línea, igual que con un canal de «Ahora TV»: se
    // guarda al pasar a pantalla completa con el botón de Inicio
    // (SelectChannelAsync, best-effort). Un solo reproductor: el
    // coordinador sustituye lo que sonara, sin doble sonido.
    [RelayCommand]
    private async Task PlayHomeInlineAsync(ChannelItemViewModel item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        try
        {
            ChannelItemViewModel? toPlay = item.Channel.Kind switch
            {
                DomainContentKind.Movie => item,
                DomainContentKind.Episode => await ResolveFirstEpisodeItemAsync(item, cancellationToken),
                _ => null,
            };
            if (toPlay is null)
            {
                ErrorMessage = "No se encontró el primer episodio de esta serie.";
                _notificationService.Notify(
                    NotificationLevel.Error,
                    $"No se encontró el primer episodio de «{SeriesGrouping.BaseTitle(item.Title)}».");
                return;
            }

            if (!toPlay.Channel.StreamUrl.IsAbsoluteUri)
            {
                ErrorMessage = PlayerViewModel.PlaybackErrorMessage;
                _notificationService.Notify(
                    NotificationLevel.Error,
                    $"No se pudo reproducir «{toPlay.Title}».");
                return;
            }

            _logService.LogInfo("Reproducción", $"Reproducir en Inicio: {toPlay.Title}.");
            _playbackCoordinator.Play(PlaybackTarget.Inline, toPlay);
            ErrorMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = PlayerViewModel.PlaybackErrorMessage;
            _notificationService.Notify(
                NotificationLevel.Error,
                $"No se pudo reproducir «{item.Title}».");
            LogPlayChannelFailed(ex);
            _logService.LogError("Reproducción", $"No se pudo reproducir en Inicio: {item.Title}.", ex);
        }
    }

    // Primer episodio de la serie del episodio tocado en Inicio, o
    // null si la serie no está en el catálogo o no tiene episodios
    // visibles. La búsqueda de la serie y la ordenación van fuera
    // del hilo de UI (el índice de series se construye al primer
    // QuerySeries) y solo se crea el item del episodio que suena,
    // nunca items del resto de la serie (pauta 70).
    private async Task<ChannelItemViewModel?> ResolveFirstEpisodeItemAsync(
        ChannelItemViewModel item,
        CancellationToken cancellationToken)
    {
        if (_catalog is null)
        {
            return null;
        }

        PlaylistEntry? first = await Task.Run(
            () => FindFirstEpisodeEntry(item),
            cancellationToken);
        return first is null ? null : CreateItem(first);
    }

    // Serie que contiene el episodio tocado (por número de entrada,
    // único en la lista) y su primer episodio: temporada numerada
    // menor (la 0 de especiales solo si no hay ninguna >= 1, y la
    // «sin temporada» la última) y, dentro, episodio menor; sin
    // número de episodio van los últimos y el desempate es el orden
    // de la lista. No se asume el orden que traiga la librería. Los
    // episodios sin título real se omiten y las variantes del mismo
    // episodio cuentan una vez, como en el detalle de la serie
    // (pautas 78-79). La consulta va acotada por grupo y título
    // base; si así no aparece (grupo distinto al de la serie), se
    // busca en el índice entero, que ya existe en la librería y no
    // crea items de UI.
    private PlaylistEntry? FindFirstEpisodeEntry(ChannelItemViewModel item)
    {
        SeriesItem? series = FindSeriesContaining(item);
        if (series is null)
        {
            return null;
        }

        List<List<PlaylistEntry>> seasons = OrderedVisibleSeasons(series);
        int? firstNumber = EpisodeNavigator.FirstEntryNumber(
            seasons.Select(season => (IReadOnlyList<int>)season.Select(episode => episode.Number).ToList()).ToList());
        return firstNumber is { } number
            ? seasons.SelectMany(season => season).FirstOrDefault(episode => episode.Number == number)
            : null;
    }

    private static bool ContainsEpisode(SeriesItem series, ChannelItemViewModel item) =>
        series.Seasons.Any(season => season.Episodes.Any(
            episode => episode.Number == item.Channel.Number));

    // Rango de temporada para «la primera»: numeradas desde la 1,
    // luego la 0 (especiales) y al final la «sin temporada».
    private static int SeasonRank(SeriesSeasonItem season) => season.Number switch
    {
        >= 1 => 0,
        0 => 1,
        _ => 2,
    };

    // Identidad de un episodio dentro de su temporada, como en
    // SeriesDetailViewModel: su número si el título lo trae, o el
    // título base si no, para no contar variantes dos veces.
    private static string EpisodeIdentity(SeriesSeasonItem season, PlaylistEntry episode)
    {
        int? episodeNumber = SeriesGrouping.EpisodeNumber(episode.Title);
        return episodeNumber is { } number
            ? $"{season.Number?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}:{number}"
            : SeriesGrouping.BaseTitle(episode.Title);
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
    // conserva seleccionado para volver a Inicio en pausa por donde
    // iba (pauta 51).
    public void PauseInline() => _playbackCoordinator.Pause(PlaybackTarget.Inline);

    // Los controles nativos del reproductor en línea han cambiado su
    // playWhenReady (pauta 55): se sincroniza el coordinador. Con el
    // OSD propio ya no hay botones nativos, pero el evento sigue
    // llegando del reproductor (p. ej. pausa impuesta por el claim).
    public void ReportInlineNativePlaybackState(bool playWhenReady) =>
        _playbackCoordinator.ReportNativePlaybackState(PlaybackTarget.Inline, playWhenReady);

    // La página de Inicio marca si está en pantalla (pauta 51):
    // solo visible puede autorreproducir al volver, si el ajuste
    // está activado.
    public void SetHomeVisible(bool visible) => _homeVisible = visible;

    // Entrada en Inicio (HomePage.OnAppearing, pauta 51): si se
    // vuelve navegando desde otra sección, lo seleccionado se
    // queda en pausa por donde iba, sin autorreproducir; solo
    // suena con el play del OSD o eligiendo algo desde Inicio.
    // Si el ajuste «Reproducir automáticamente al volver a
    // Inicio» está activado, reanuda como antes. Pero si se
    // vuelve saliendo de pantalla completa, continúa tal como
    // estaba allí: sonando si sonaba, en pausa si estaba en
    // pausa (aclaración de David en la prueba de la PR #7).
    // Devuelve true si debe sonar (la página reafirma con Play()).
    public bool ResumeInline()
    {
        if (_playbackCoordinator.CurrentChannel is null)
        {
            return false;
        }

        if (_playbackCoordinator.ActiveTarget == PlaybackTarget.Fullscreen)
        {
            // Suena a pantalla completa: Inicio no le quita el
            // relevo por aparecer debajo.
            return false;
        }

        if (_playbackCoordinator.ConsumeInlineTransfer())
        {
            return _playbackCoordinator.IsPlaying;
        }

        if (_autoPlayOnReturnHome)
        {
            if (_playbackCoordinator.IsPlaying
                && _playbackCoordinator.ActiveTarget == PlaybackTarget.Inline)
            {
                return true;
            }

            _playbackCoordinator.ResumePlayback(PlaybackTarget.Inline);
            return true;
        }

        _playbackCoordinator.PauseOnTarget(PlaybackTarget.Inline);
        return false;
    }

    // Tras leer los ajustes al entrar en Inicio: si la
    // autorreproducción está activada y Inicio sigue en pantalla,
    // lo seleccionado en pausa empieza a sonar. En la primera
    // entrada los ajustes aún no se habían leído cuando la página
    // apareció; sin esto, el ajuste no se aplicaría hasta la
    // siguiente vuelta a Inicio.
    private void ApplyHomeReturnPlayback()
    {
        if (!_homeVisible || !_autoPlayOnReturnHome)
        {
            return;
        }

        if (_playbackCoordinator.CurrentChannel is not null
            && !_playbackCoordinator.IsPlaying
            && _playbackCoordinator.ActiveTarget is PlaybackTarget.Inline or PlaybackTarget.None)
        {
            _playbackCoordinator.ResumePlayback(PlaybackTarget.Inline);
        }
    }

    // Doble toque en el vídeo en línea (decisión de David del
    // 2027-01-01): lado derecho avanza y lado izquierdo
    // retrocede el intervalo de Ajustes (10 s por defecto).
    // El intervalo se lee en cada doble toque para que un
    // cambio en Ajustes valga sin reiniciar.
    public async Task DoubleTapSeekAsync(bool forward, CancellationToken cancellationToken = default)
    {
        int seconds = _playerSettingsStore is null
            ? IPlayerSettingsStore.DefaultSeekIntervalSeconds
            : await _playerSettingsStore.GetSeekIntervalSecondsAsync(cancellationToken);
        Osd.SeekBy(TimeSpan.FromSeconds(forward ? seconds : -seconds));
    }

    // Play/pausa del OSD en línea (pauta 51): pausa mantiene lo
    // seleccionado en pausa; play reanuda por donde iba.
    public void ToggleInlinePlayPause()
    {
        if (_playbackCoordinator.CurrentChannel is null)
        {
            return;
        }

        if (_playbackCoordinator.IsPlaying
            && _playbackCoordinator.ActiveTarget == PlaybackTarget.Inline)
        {
            _playbackCoordinator.Pause(PlaybackTarget.Inline);
        }
        else
        {
            _playbackCoordinator.ResumePlayback(PlaybackTarget.Inline);
        }
    }

    // Stop del OSD en línea (pauta 51): ningún canal seleccionado,
    // Inicio enseña «Canal no seleccionado».
    public void StopInlineSelection() => _playbackCoordinator.StopAndClearSelection();

    // Posición del reproductor en línea (sondeo de la vista): OSD,
    // posición guardada para retomar y resolución del siguiente
    // episodio cuando se acerca el final. Solo se guarda la de un
    // VOD con posición o duración: la de un directo o un 0 sin
    // duración pisaba la posición válida que había que retomar.
    public void ReportInlinePosition(TimeSpan position, TimeSpan duration)
    {
        Osd.UpdatePosition(position, duration);
        if (InlineChannel is { } channel)
        {
            if (channel.Channel.Kind is not DomainContentKind.Live
                && (position > TimeSpan.Zero || duration > TimeSpan.Zero))
            {
                _playbackCoordinator.ReportPosition(channel, position);
            }

            if (channel.Channel.Kind is DomainContentKind.Episode
                && _nextInlineEpisodeForEntry != channel.Channel.Number)
            {
                _nextInlineEpisodeForEntry = channel.Channel.Number;
                _ = SafeFireAndForget.RunAsync(
                    ResolveNextInlineEpisodeAsync(channel),
                    _logger);
            }
        }
    }

    // Lo que suena sigue siendo ese episodio en ese reproductor:
    // tras los await de resolver el siguiente capítulo, si el
    // usuario ya pulsó el botón, hizo STOP o eligió otra cosa,
    // no se reproduce nada encima ni se pausa lo nuevo.
    private bool IsStillCurrent(PlaybackTarget target, int entryNumber) =>
        _playbackCoordinator.ActiveTarget == target
        && _playbackCoordinator.CurrentChannel?.Channel.Number == entryNumber;

    public void ReportInlineTracks(
        IReadOnlyList<PlayerTrackOption> audioTracks,
        IReadOnlyList<PlayerTrackOption> subtitleTracks) =>
        Osd.SetTracks(audioTracks, subtitleTracks);

    // El VOD en línea terminó (pauta 51): siguiente capítulo
    // automático si toca; si es una película o el último episodio
    // sin siguiente, como darle al stop: se deselecciona
    // (decisión de David en la revisión de la PR #7).
    public async Task HandleInlinePlaybackEndedAsync(CancellationToken cancellationToken = default)
    {
        ChannelItemViewModel? current = InlineChannel;
        if (current is null)
        {
            return;
        }

        PlaybackEndedOutcome outcome = await HandlePlaybackEndedAsync(
            current,
            PlaybackTarget.Inline,
            cancellationToken);
        if (outcome is PlaybackEndedOutcome.PausedAtEnd)
        {
            Osd.Show();
        }
    }

    // Fin de un VOD en el reproductor indicado: episodio con
    // siguiente y automático activado pasa solo al siguiente;
    // episodio con siguiente y automático desactivado se queda en
    // pausa al final (el botón «Siguiente capítulo» sigue ahí);
    // película terminada o último episodio sin siguiente es como
    // darle al stop: se deselecciona. Si mientras se resolvía el
    // siguiente el usuario ya puso otra cosa (botón, STOP, otra
    // elección), no se toca su elección.
    public async Task<PlaybackEndedOutcome> HandlePlaybackEndedAsync(
        ChannelItemViewModel current,
        PlaybackTarget target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (!IsStillCurrent(target, current.Channel.Number))
        {
            return PlaybackEndedOutcome.Ignored;
        }

        if (current.Channel.Kind is DomainContentKind.Episode)
        {
            ChannelItemViewModel? next = await ResolveNextEpisodeItemAsync(
                current,
                cancellationToken);
            if (!IsStillCurrent(target, current.Channel.Number))
            {
                return PlaybackEndedOutcome.Ignored;
            }

            if (next is not null
                && await _appSettingsStore.GetAutoPlayNextEpisodeAsync(cancellationToken))
            {
                if (!IsStillCurrent(target, current.Channel.Number))
                {
                    return PlaybackEndedOutcome.Ignored;
                }

                _logService.LogInfo("Reproducción", $"Siguiente capítulo ({target}): {next.Title}.");
                _playbackCoordinator.Play(target, next);
                return PlaybackEndedOutcome.AdvancedToNextEpisode;
            }

            if (next is not null)
            {
                _playbackCoordinator.PauseOnTarget(target);
                return PlaybackEndedOutcome.PausedAtEnd;
            }
        }
        else if (current.Channel.Kind is DomainContentKind.Live)
        {
            _playbackCoordinator.PauseOnTarget(target);
            return PlaybackEndedOutcome.PausedAtEnd;
        }

        _logService.LogInfo("Reproducción", $"Fin de {current.Title}: se deselecciona, como el stop.");
        _playbackCoordinator.StopAndClearSelection();
        return PlaybackEndedOutcome.StoppedAndCleared;
    }

    // Botón «Siguiente capítulo» del OSD en línea: salta ya al
    // siguiente episodio, suene el ajuste automático o no.
    public async Task PlayNextInlineEpisodeAsync(CancellationToken cancellationToken = default)
    {
        ChannelItemViewModel? current = InlineChannel;
        if (current is null || current.Channel.Kind is not DomainContentKind.Episode)
        {
            return;
        }

        ChannelItemViewModel? next = _nextInlineEpisodeForEntry == current.Channel.Number
            ? _nextInlineEpisode
            : await ResolveNextEpisodeItemAsync(current, cancellationToken);
        if (next is not null
            && IsStillCurrent(PlaybackTarget.Inline, current.Channel.Number))
        {
            _logService.LogInfo("Reproducción", $"Siguiente capítulo en Inicio: {next.Title}.");
            _playbackCoordinator.Play(PlaybackTarget.Inline, next);
        }
    }

    // Siguiente capítulo en el reproductor indicado (pauta 51):
    // automático al terminar si el ajuste está activado, o ya con
    // el botón «Siguiente capítulo» de los últimos 10 s. Devuelve
    // si empezó a sonar el siguiente.
    public async Task<bool> TryPlayNextEpisodeAsync(
        ChannelItemViewModel current,
        PlaybackTarget target,
        bool onlyIfAutoPlayEnabled,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (current.Channel.Kind is not DomainContentKind.Episode)
        {
            return false;
        }

        if (onlyIfAutoPlayEnabled
            && !await _appSettingsStore.GetAutoPlayNextEpisodeAsync(cancellationToken))
        {
            return false;
        }

        ChannelItemViewModel? next = await ResolveNextEpisodeItemAsync(current, cancellationToken);
        if (next is null
            || !IsStillCurrent(target, current.Channel.Number))
        {
            // Sin siguiente, o mientras se resolvía el usuario ya
            // puso otra cosa (botón pulsado, STOP, otra elección):
            // no se reproduce nada encima.
            return false;
        }

        _logService.LogInfo("Reproducción", $"Siguiente capítulo ({target}): {next.Title}.");
        _playbackCoordinator.Play(target, next);
        return true;
    }

    private async Task ResolveNextInlineEpisodeAsync(ChannelItemViewModel current)
    {
        ChannelItemViewModel? next = await ResolveNextEpisodeItemAsync(current, CancellationToken.None);
        if (_nextInlineEpisodeForEntry == current.Channel.Number
            && IsStillCurrent(PlaybackTarget.Inline, current.Channel.Number))
        {
            _nextInlineEpisode = next;
            Osd.SetHasNextEpisode(next is not null);
        }
    }

    // Siguiente episodio del que suena (pauta 51): siguiente de su
    // temporada y, si no hay, primero de la siguiente temporada.
    // Solo se crea el item del episodio devuelto (pauta 70).
    public async Task<ChannelItemViewModel?> ResolveNextEpisodeItemAsync(
        ChannelItemViewModel current,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (_catalog is null || current.Channel.Kind is not DomainContentKind.Episode)
        {
            return null;
        }

        PlaylistEntry? next = await Task.Run(
            () => FindNextEpisodeEntry(current),
            cancellationToken);
        return next is null ? null : CreateItem(next);
    }

    private PlaylistEntry? FindNextEpisodeEntry(ChannelItemViewModel current)
    {
        SeriesItem? series = FindSeriesContaining(current);
        if (series is null)
        {
            return null;
        }

        List<List<PlaylistEntry>> seasons = OrderedVisibleSeasons(series);
        int? nextNumber = EpisodeNavigator.NextEntryNumber(
            seasons.Select(season => (IReadOnlyList<int>)season.Select(episode => episode.Number).ToList()).ToList(),
            current.Channel.Number);
        return nextNumber is { } number
            ? seasons.SelectMany(season => season).FirstOrDefault(episode => episode.Number == number)
            : null;
    }

    // Temporadas y episodios de la serie de un episodio, para la
    // barra lateral (pauta 51): solo esa serie, temporadas
    // ordenadas y episodios visibles sin variantes repetidas. No
    // crea items de UI: la barra crea solo los de su ventana.
    public IReadOnlyList<(string Label, IReadOnlyList<PlaylistEntry> Episodes)> SeriesSidebarSeasons(
        ChannelItemViewModel current)
    {
        ArgumentNullException.ThrowIfNull(current);
        SeriesItem? series = FindSeriesContaining(current);
        if (series is null)
        {
            return [];
        }

        var result = new List<(string Label, IReadOnlyList<PlaylistEntry> Episodes)>();
        foreach (SeriesSeasonItem season in series.Seasons
            .OrderBy(SeasonRank)
            .ThenBy(season => season.Number ?? int.MaxValue))
        {
            List<PlaylistEntry> episodes = VisibleEpisodes(season);
            if (episodes.Count == 0)
            {
                continue;
            }

            string label = season.Number is { } number
                ? $"Temporada {number}"
                : "Sin temporada";
            result.Add((label, episodes));
        }

        return result;
    }

    // Tocar una fila de la barra lateral (pauta 51): reproduce a
    // pantalla completa sin salir, con selector de variantes si
    // es un canal agrupado como en Canales, y guarda historial
    // como en Canales. Devuelve si empezó a sonar (si el usuario
    // cancela el selector, no).
    // Historial best-effort (decisión de David: que se vea el
    // canal aunque no se guarde el historial): si guardarlo
    // falla se loguea sin la URL y se reproduce igual, sin
    // enseñar error por un fallo auxiliar. La cancelación no se
    // traga.
    private async Task RecordHistoryBestEffortAsync(
        ChannelItemViewModel item,
        CancellationToken cancellationToken)
    {
        try
        {
            await _historyStore.AddAsync(item.Channel.StreamUrl, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogRecordHistoryFailed(ex);
            _logService.LogWarning(
                "Historial",
                "No se pudo guardar en el historial; se reproduce igual.",
                ex);
        }
    }

    public async Task<bool> PlayFromPlayerSidebarAsync(
        ChannelItemViewModel item,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        try
        {
            ChannelItemViewModel? toPlay = await ResolveVariantAsync(item, cancellationToken);
            if (toPlay is null)
            {
                return false;
            }

            // Cambiar desde el panel guarda historial igual que
            // desde Canales (decisión de David en la revisión de
            // la PR #7), best-effort: si falla, se reproduce igual.
            await RecordHistoryBestEffortAsync(toPlay, cancellationToken);
            _logService.LogInfo("Reproducción", $"Cambiar desde la barra lateral: {toPlay.Title}.");
            _playbackCoordinator.Play(PlaybackTarget.Fullscreen, toPlay);
            ErrorMessage = null;
            return true;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = PlayerViewModel.PlaybackErrorMessage;
            _notificationService.Notify(
                NotificationLevel.Error,
                $"No se pudo reproducir «{item.Title}».");
            LogPlayChannelFailed(ex);
            _logService.LogError(
                "Reproducción",
                $"No se pudo reproducir desde la barra lateral: {item.Title}.",
                ex);
            return false;
        }
    }

    // Serie que contiene un episodio (por número de entrada, único
    // en la lista): consulta acotada por grupo y título base y, si
    // así no aparece, el índice entero de la librería, que no crea
    // items de UI.
    private SeriesItem? FindSeriesContaining(ChannelItemViewModel item)
    {
        PlaylistCatalog? catalog = _catalog;
        if (catalog is null)
        {
            return null;
        }

        SeriesPage page = catalog.QuerySeries(new SeriesQuery
        {
            Group = string.IsNullOrWhiteSpace(item.Group) ? null : item.Group,
            SearchText = SeriesGrouping.BaseTitle(item.Title),
            Skip = 0,
            Take = int.MaxValue,
        });
        return page.Items.FirstOrDefault(candidate => ContainsEpisode(candidate, item))
            ?? AllSeries(groupName: null, searchText: null)
                .FirstOrDefault(candidate => ContainsEpisode(candidate, item));
    }

    // Temporadas ordenadas (numeradas desde la 1, luego la 0 de
    // especiales y al final «sin temporada») con sus episodios
    // visibles ordenados y sin variantes repetidas (pautas 78-79).
    private static List<List<PlaylistEntry>> OrderedVisibleSeasons(SeriesItem series) =>
        series.Seasons
            .OrderBy(SeasonRank)
            .ThenBy(season => season.Number ?? int.MaxValue)
            .Select(VisibleEpisodes)
            .Where(episodes => episodes.Count > 0)
            .ToList();

    private static List<PlaylistEntry> VisibleEpisodes(SeriesSeasonItem season)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return season.Episodes
            .Where(episode => EntryTitle.HasRealTitle(episode.Title)
                && seen.Add(EpisodeIdentity(season, episode)))
            .OrderBy(episode => SeriesGrouping.EpisodeNumber(episode.Title) ?? int.MaxValue)
            .ThenBy(episode => episode.Number)
            .ToList();
    }

    // Aplica el estado del coordinador al reproductor en línea
    // (pautas 51, 52 y 55): un solo reproductor suena a la vez, la
    // pausa para el audio de verdad y la fuente es la URL como
    // string. En pausa en Inicio la fuente se conserva (frame y
    // posición por donde iba); si el activo es pantalla completa,
    // Inicio se vacía; sin canal seleccionado (stop del OSD),
    // «Canal no seleccionado».
    private void OnPlaybackChanged(object? sender, EventArgs e)
    {
        if (_playbackCoordinator.IsPlaying && _playbackCoordinator.CurrentChannel is not null)
        {
            ErrorMessage = null;
        }

        InlineIsPlaying = _playbackCoordinator.IsPlaying
            && _playbackCoordinator.ActiveTarget == PlaybackTarget.Inline;

        ChannelItemViewModel? channel = _playbackCoordinator.CurrentChannel;
        if (channel is null || _playbackCoordinator.ActiveTarget == PlaybackTarget.Fullscreen)
        {
            // La posición a retomar se notifica antes de vaciar la
            // fuente: el binding la carga sincrónicamente y su
            // manejador lee la posición ya notificada.
            InlineChannel = null;
            InlineNowPlaying = null;
            _nextInlineEpisode = null;
            _nextInlineEpisodeForEntry = -1;
            OnPropertyChanged(nameof(InlineResumePosition));
            InlineSource = null;
            Osd.SetSelection(null, isLive: true, isPlaying: false, entryNumber: null);
            return;
        }

        if (_playbackCoordinator.ActiveTarget != PlaybackTarget.Inline)
        {
            // Parado por ciclo de vida con canal conservado: Inicio
            // lo enseñará en pausa al entrar (ResumeInline); hasta
            // entonces no se carga la fuente en una vista que no se
            // ve.
            InlineChannel = null;
            InlineNowPlaying = null;
            _nextInlineEpisode = null;
            _nextInlineEpisodeForEntry = -1;
            OnPropertyChanged(nameof(InlineResumePosition));
            InlineSource = null;
            Osd.SetSelection(null, isLive: true, isPlaying: false, entryNumber: null);
            return;
        }

        if (InlineChannel != channel || InlineSource is null)
        {
            InlineChannel = channel;
            // Antes de asignar la fuente, no después: al asignarla
            // el binding la carga sincrónicamente y lee la
            // posición a retomar, que debe ser ya la de este canal
            // y no la del anterior.
            OnPropertyChanged(nameof(InlineResumePosition));
            InlineSource = channel.Channel.StreamUrl.AbsoluteUri;
            InlineNowPlaying = channel.Title;
            _nextInlineEpisode = null;
            _nextInlineEpisodeForEntry = -1;
            Osd.SetHasNextEpisode(false);
        }
        else
        {
            OnPropertyChanged(nameof(InlineResumePosition));
        }

        Osd.SetSelection(
            channel.Title,
            channel.Channel.Kind is DomainContentKind.Live,
            InlineIsPlaying,
            channel.Channel.Number);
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

    // Cede el hilo dos veces tras activar el spinner: un solo
    // Task.Yield() no garantiza que Android pinte un frame con el
    // overlay antes de que la continuación siga (la cola del hilo de
    // UI puede correr antes que el vsync), y con el trabajo cacheado
    // IsBusy volvía a false sin que el spinner se hubiera visto nunca
    // al cambiar de sección. La segunda cesión deja pasar el frame.
    // Sin retardos artificiales: solo ceder.
    internal static async Task YieldForSpinnerAsync()
    {
        await Task.Yield();
        await Task.Yield();
    }

    private void EndBusy()
    {
        _busyCount = Math.Max(0, _busyCount - 1);
        IsBusy = _busyCount > 0;
    }

    public Task WhenFilterAppliedAsync() => WaitForPendingFilterAsync();

    // Espera a TODOS los refiltros lanzados, no solo al último:
    // los descartados por secuencia también cuentan en el
    // contador del spinner hasta que terminan, y esperar solo
    // el último dejaba IsBusy a true al comprobar (flake del
    // CI #20 en Cine, mismo patrón aquí y en Series).
    private async Task WaitForPendingFilterAsync()
    {
        while (true)
        {
            Task[] pending = [.. _pendingFilterTasks.Where(task => !task.IsCompleted)];
            if (pending.Length == 0)
            {
                break;
            }

            try
            {
                await Task.WhenAll(pending);
            }
            catch (Exception ex)
            {
                // El rebuild ya loguea su fallo; esperar el filtro
                // nunca debe relanzarlo a quien entra en una sección.
                LogFilterFailed(ex);
            }
        }

        _pendingFilterTasks.RemoveAll(task => task.IsCompleted);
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
            && _pendingFilterTasks.All(task => task.IsCompleted))
        {
            return Task.CompletedTask;
        }

        int sequence = ++_filterSequence;
        BeginBusy();
        Task task = RebuildVisibleChannelsAsync(sequence, signature);
        _pendingFilterTasks.Add(task);
        return task;
    }

    private async Task RebuildVisibleChannelsAsync(int sequence, FilterSignature signature)
    {
        try
        {
            await YieldForSpinnerAsync();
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
        _favouritesVersion,
        _catalogueGeneration);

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
                // El filtro o el catálogo cambió mientras se
                // consultaba: esta ventana ya no es la siguiente. Se
                // reconstruye la primera ventana con la firma vigente
                // para que el disparador de scroll no quede atascado
                // esperando un cambio de conteo que no llega.
                ScheduleApplyFilter(FilterApplyMode.SkipIfUnchanged);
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
        string preferredAudio = TrackLanguages.NormalizeAudioCode(
            await _appSettingsStore.GetPreferredAudioLanguageAsync(cancellationToken));
        string preferredSubtitle = TrackLanguages.NormalizeSubtitleCode(
            await _appSettingsStore.GetPreferredSubtitleLanguageAsync(cancellationToken));
        bool autoPlayOnReturnHome =
            await _appSettingsStore.GetAutoPlayOnReturnHomeAsync(cancellationToken);
        if (preferredAudio != _preferredAudioLanguage)
        {
            _preferredAudioLanguage = preferredAudio;
            OnPropertyChanged(nameof(PreferredAudioLanguage));
        }

        if (preferredSubtitle != _preferredSubtitleLanguage)
        {
            _preferredSubtitleLanguage = preferredSubtitle;
            OnPropertyChanged(nameof(PreferredSubtitleLanguage));
        }

        _autoPlayOnReturnHome = autoPlayOnReturnHome;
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
            _catalogueGeneration++;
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
        // Origen capturado al entrar, antes de cualquier await: si
        // durante el selector o la carga el usuario cambia de
        // sección, atrás debe volver a donde tocó el canal.
        string? originPage = _navigation.CurrentPageName;
        try
        {
            ChannelItemViewModel? toPlay = await ResolveVariantAsync(channel, cancellationToken);
            if (toPlay is null)
            {
                return;
            }

            // Si la navegación a PlayerPage falla tras ordenar
            // reproducir, la reproducción se para (OQ-3 de la PR #5).
            // El historial va antes de navegar pero es best-effort
            // (OQ-1 de la PR #6, decisión de David: «que se vea el
            // canal aunque no se guarde el historial»): si guardarlo
            // falla se loguea sin la URL y se navega igual, sin
            // enseñar error de reproducción por un fallo auxiliar.
            // La cancelación no se traga: con el token cancelado la
            // excepción sigue su camino y para la reproducción.
            await _playerViewModel.PlayChannelAndNavigateAsync(
                toPlay,
                async token =>
                {
                    try
                    {
                        await _historyStore.AddAsync(toPlay.Channel.StreamUrl, token);
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested)
                    {
                        LogRecordHistoryFailed(ex);
                        _logService.LogWarning(
                            "Historial",
                            "No se pudo guardar el canal en el historial; se reproduce igual.",
                            ex);
                    }

                    await NavigateToPlayerAsync(originPage, token);
                },
                cancellationToken);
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

    // Entrar a pantalla completa desde Inicio (botón del OSD,
    // botón «Pantalla completa» o rotar a horizontal, pauta 51):
    // si sonaba, sigue sonando; si estaba en pausa, entra en
    // pausa por donde iba, sin autorreproducir.
    [RelayCommand]
    private async Task EnterInlineFullscreenAsync(CancellationToken cancellationToken)
    {
        if (InlineChannel is not { } channel || _navigatingToPlayer)
        {
            return;
        }

        if (InlineIsPlaying)
        {
            await SelectChannelAsync(channel, cancellationToken);
            return;
        }

        _navigatingToPlayer = true;
        try
        {
            _playerViewModel.PreparePausedEntry();
            _playbackCoordinator.PauseOnTarget(PlaybackTarget.Fullscreen);
            try
            {
                await _historyStore.AddAsync(channel.Channel.StreamUrl, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogRecordHistoryFailed(ex);
            }

            await NavigateToPlayerAsync("HomePage", cancellationToken);
            ErrorMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Sin página de reproductor, lo seleccionado vuelve a
            // Inicio en pausa, no queda a pantalla completa sin
            // página.
            _playbackCoordinator.PauseOnTarget(PlaybackTarget.Inline);
            ErrorMessage = PlayerViewModel.PlaybackErrorMessage;
            LogPlayChannelFailed(ex);
            _logService.LogError(
                "Reproducción",
                $"No se pudo abrir el reproductor a pantalla completa: {channel.Title}.",
                ex);
        }
        finally
        {
            _navigatingToPlayer = false;
        }
    }

    [RelayCommand]
    private async Task GoToChannelsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _navigation.GoToAsync("//ChannelsPage");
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
            await _navigation.GoToAsync("//MoviesPage");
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
            await _navigation.GoToAsync("MoviesAllPage");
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
            await _navigation.GoToAsync("//SeriesPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo abrir la página de series.";
            LogNavigateFailed(ex);
        }
    }

    // Ruta al detalle de una serie, con su clave como parámetro. La
    // ruta va por nombre, nunca por tipo de página: la presentación
    // no conoce las vistas de cada app.
    public static string SeriesDetailRoute(string seriesKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seriesKey);
        return $"SeriesDetailPage?series={Uri.EscapeDataString(seriesKey)}";
    }

    private async Task NavigateToSeriesDetailAsync(string seriesKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _navigation.GoToAsync(SeriesDetailRoute(seriesKey));
    }

    [RelayCommand]
    private async Task GoToAddPlaylistAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _navigation.GoToAsync("AddPlaylistPage");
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
        int FavouritesVersion,
        int CatalogueGeneration)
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

    // Sin la URL del stream: puede llevar credenciales y este sink
    // no redacta (el aviso con detalle va al servicio de logs, que
    // sí redacta las URLs antes de escribir).
    [LoggerMessage(EventId = 11, Level = LogLevel.Warning, Message = "Failed to record the channel in the history; playback continues.")]
    private partial void LogRecordHistoryFailed(Exception exception);
}
