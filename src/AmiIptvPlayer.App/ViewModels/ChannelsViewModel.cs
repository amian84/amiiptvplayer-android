using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Input;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Channels;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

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
    private readonly TimeProvider _timeProvider;
    private readonly List<ChannelItemViewModel> _allChannels = [];
    private bool _initialized;

    // Matching persistido canal -> canal EPG (por URL de stream), con la
    // fecha y la fuente de la guía para la que se calculó. Null si aún
    // no se ha cargado/regenerado en esta sesión.
    private Dictionary<string, string>? _epgMatches;
    private DateTimeOffset _epgMatchesLoadedAt;
    private string? _epgMatchesSourceHash;

    // Ajustes de visualización (Ajustes): ocultar separadores y agrupar
    // canales repetidos, ambos activados por defecto, y ocultar el
    // contenido para adultos, DESACTIVADO por defecto (pauta 40).
    private bool _hideSeparators = true;
    private bool _groupChannels = true;
    private bool _hideAdultContent;

    // Todos los grupos de la lista cargada, en orden: el slide (GroupNames)
    // se reconstruye a partir de aquí quitando los grupos de adultos
    // cuando el ajuste está activado.
    private List<string> _allGroupNames = [];

    // Lista filtrada y agrupada completa (cacheada en memoria) y cuántos
    // de sus elementos se muestran ya en VisibleChannels: la lista se
    // pagina de 20 en 20 al hacer scroll, sin volver a descargar nada.
    private List<ChannelItemViewModel> _filteredItems = [];
    private int _visibleItemCount;

    // Firma del último filtro aplicado: ApplyFilter no reconstruye
    // VisibleChannels si nada ha cambiado desde la última aplicación.
    private FilterSignature? _lastAppliedSignature;
    private int _channelsVersion;

    // Mientras está activo, los cambios de propiedad no aplican el
    // filtro: ResetFilter aplica una sola vez al final.
    private bool _suppressFilterApply;

    // Spinner con contador (pauta 59): varias operaciones pueden estar
    // en curso a la vez (entrada en una sección, carga de la lista y
    // refiltro asíncrono) y el overlay solo se baja cuando termina la
    // última; con un bool, la primera en terminar apagaba el spinner
    // mientras las demás seguían bloqueando la UI.
    private int _busyCount;

    // Refiltro asíncrono (pauta 59): número de secuencia del último
    // refiltro lanzado y su tarea. Si llega otro cambio de filtro
    // mientras uno se calcula fuera del hilo de UI, el resultado viejo
    // se descarta por secuencia y solo se aplica el último.
    private int _filterSequence;
    private Task _pendingFilterTask = Task.CompletedTask;

    // Enriquecimiento EPG en segundo plano (pauta 58): secuencia del
    // último lanzado y su tarea. La carga de la lista ya no espera a la
    // EPG (descarga si caducó, deserializar la guía, matching y aplicar
    // el programa a cada canal bloqueaban la splash decenas de
    // segundos con listas grandes aunque la lista viniera de caché);
    // se entra a la app y la EPG se aplica detrás. Si se recarga la
    // lista mientras tanto, el enriquecimiento viejo se descarta por
    // secuencia y no toca los canales nuevos.
    private int _epgSequence;
    private Task _pendingEpgTask = Task.CompletedTask;

    // Refresco de la lista en segundo plano (pauta 61): secuencia del
    // último lanzado y su tarea, igual que el enriquecimiento EPG. Con
    // copia local el arranque entra con la copia y la actualización
    // por intervalo o «refrescar al arrancar» descarga detrás; si se
    // recarga o se cambia de lista mientras tanto, el refresco viejo
    // se descarta por secuencia.
    private int _playlistRefreshSequence;
    private Task _pendingPlaylistRefreshTask = Task.CompletedTask;

    // Mientras se navega al reproductor, un segundo toque (en otro canal,
    // en «Pantalla completa» o en la ficha) se ignora: sin este guard dos
    // GoToAsync concurrentes apilan dos PlayerPage, cada una con su propio
    // reproductor sonando a la vez. Se libera en finally, también cuando
    // la navegación falla.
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
        _timeProvider = dependencies.TimeProvider;
        _playbackCoordinator.PlaybackChanged += OnPlaybackChanged;
    }

    public const string AllGroupsLabel = "Todos";

    // Elementos visibles por página al hacer scroll.
    public const int VisiblePageSize = 20;

    public IReadOnlyList<ChannelItemViewModel> AllChannels => _allChannels;

    // Lista activa cargada en memoria y su nº de canales (pauta 66):
    // Ajustes los lee para su contador y se suscribe a sus cambios,
    // así el contador se refresca cuando cambia la lista activa o se
    // recarga su contenido, sin quedarse con el número de la lista
    // anterior. ActivePlaylistId también sirve para reaplicar la EPG
    // sin recargar la lista cuando cambia la fuente en Ajustes
    // (pauta 60).
    [ObservableProperty]
    private string? _activePlaylistId;

    [ObservableProperty]
    private int _channelCount;

    // Ajuste de Ajustes (pauta 40): con él activado, los grupos de
    // adultos no se muestran en ninguna sección. Cine y Series lo leen
    // para aplicar el mismo filtro en sus propias listas.
    public bool HideAdultContent => _hideAdultContent;

    public ObservableCollection<ChannelItemViewModel> VisibleChannels { get; } = [];

    public ObservableCollection<string> GroupNames { get; } = [];

    // Inicio: canales en directo, películas y series para los carruseles.
    public ObservableCollection<ChannelItemViewModel> NowPlayingItems { get; } = [];

    public ObservableCollection<ChannelItemViewModel> TopMovies { get; } = [];

    public ObservableCollection<ChannelItemViewModel> TopSeries { get; } = [];

    public ObservableCollection<ContentSection> MovieSections { get; } = [];

    // Series agrupadas por título base, con sus temporadas y episodios.
    public ObservableCollection<SeriesGroup> SeriesGroups { get; } = [];

    public bool HasNoMovieSections => MovieSections.Count == 0;

    public bool HasNoSeriesGroups => SeriesGroups.Count == 0;

    [ObservableProperty]
    private string _selectedGroupName = AllGroupsLabel;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private ChannelItemViewModel? _selectedChannel;

    // Serie seleccionada en SeriesPage: al elegirla se abre su detalle
    // (temporadas y episodios) y la selección se limpia.
    [ObservableProperty]
    private SeriesGroup? _selectedSeriesGroup;

    [ObservableProperty]
    private string? _selectedGroup;

    [ObservableProperty]
    private bool _showFavouritesOnly;

    [ObservableProperty]
    private ContentKind? _filterKind;

    // Submenú de Favoritos: Canales (Live), Películas (Movie) o Series (Episode).
    [ObservableProperty]
    private ContentKind? _favouriteKind;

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
    // (pauta 55): se liga al IsPlaying del ExoPlayerView, así una pausa
    // del coordinador pausa el reproductor nativo de verdad (antes la
    // pausa conservaba la fuente y nadie paraba el audio) y una
    // reanudación lo reproduce sin depender de que la página llame a
    // Play(). False en pausa y cuando el activo es pantalla completa.
    [ObservableProperty]
    private bool _inlineIsPlaying;

    public bool HasInlineChannel => InlineChannel is not null;

    public bool HasNoInlineChannel => InlineChannel is null;

    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        InitializeCoreAsync(forceRefresh: false, cancellationToken);

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        _initialized = false;
        ResetFilter();
        await InitializeAsync(cancellationToken);
    }

    // Fuerza la descarga de la lista activa aunque la caché esté vigente
    // (botón «Refrescar lista ahora» en Ajustes, pauta 53). Como
    // ReloadAsync, resetea el filtro y vuelve a cargar.
    public async Task RefreshPlaylistAsync(CancellationToken cancellationToken = default)
    {
        _initialized = false;
        ResetFilter();
        await InitializeCoreAsync(forceRefresh: true, cancellationToken);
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
            if (await RefreshDisplaySettingsAsync(token))
            {
                await BuildHomeCarouselsAndSectionsAsync();
            }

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
            if (await RefreshDisplaySettingsAsync(token))
            {
                await BuildHomeCarouselsAndSectionsAsync();
            }

            if (await ShouldResetFiltersAsync(token))
            {
                ResetFilter();
            }
        }, cancellationToken);

    public Task EnterFavouritesTabAsync(CancellationToken cancellationToken = default) =>
        EnterTabAsync("Favoritos", async token =>
        {
            if (await RefreshDisplaySettingsAsync(token))
            {
                await BuildHomeCarouselsAndSectionsAsync();
            }

            if (await ShouldResetFiltersAsync(token))
            {
                ResetFilter();
            }

            FilterKind = null;
            ShowFavouritesOnly = true;
            FavouriteKind = ContentKind.Live;
        }, cancellationToken);

    public Task EnterMoviesTabAsync(CancellationToken cancellationToken = default) =>
        EnterTabAsync("Cine", async token =>
        {
            if (await RefreshDisplaySettingsAsync(token))
            {
                await BuildHomeCarouselsAndSectionsAsync();
            }

            if (await ShouldResetFiltersAsync(token))
            {
                ResetFilter();
            }

            ShowFavouritesOnly = false;
            FilterKind = ContentKind.Movie;
        }, cancellationToken);

    public Task EnterSeriesTabAsync(CancellationToken cancellationToken = default) =>
        EnterTabAsync("Series", async token =>
        {
            if (await RefreshDisplaySettingsAsync(token))
            {
                await BuildHomeCarouselsAndSectionsAsync();
            }

            if (await ShouldResetFiltersAsync(token))
            {
                ResetFilter();
            }

            ShowFavouritesOnly = false;
            FilterKind = ContentKind.Episode;
        }, cancellationToken);

    // Entrada común a cada pestaña: el spinner se activa al aparecer y
    // se cede una vez para que se pinte aunque la vista ya esté cacheada
    // e instantánea; al terminar la preparación se baja siempre. Sin
    // Task.Delay: solo el trabajo real y una cesión.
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
            // La preparación puede lanzar refiltros asíncronos (pauta
            // 59): la entrada en la sección no termina —y el spinner no
            // se baja— hasta que la lista visible es la definitiva.
            await WaitForPendingFilterAsync();
            EndBusy();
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
        // Una carga nueva invalida cualquier refresco en segundo plano
        // anterior (pauta 61): si aún está descargando, su resultado
        // ya no se aplica sobre esta carga.
        _playlistRefreshSequence++;
        BeginBusy();
        ErrorMessage = null;
        HasNoPlaylist = false;

        try
        {
            SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);
            if (active is null)
            {
                HasNoPlaylist = true;
                // Sin lista activa no hay canales que contar (pauta 66):
                // el contador de Ajustes no se queda con el de la
                // lista que hubiera cargada antes.
                ActivePlaylistId = null;
                ChannelCount = 0;
                _logService.LogInfo("Lista", "Sin lista activa guardada.");
                return;
            }

            // La lista puede venir de la caché local o de la descarga,
            // según la política de refresco (pauta 53). Null solo cuando
            // no hay lista que mostrar: sin caché y descarga fallida; en
            // ese caso ErrorMessage ya está puesto y _initialized reseteado
            // para reintentarlo en la próxima entrada en una pestaña.
            (Playlist? playlist, bool refreshInBackground) =
                await LoadPlaylistWithCacheAsync(active, forceRefresh, cancellationToken);
            if (playlist is null)
            {
                return;
            }

            _logService.LogInfo("Tiempos", $"Lista obtenida (caché o descarga) en {ElapsedMilliseconds(loadStarted)} ms.");
            await ApplyPlaylistAsync(active, playlist, resetGroup: true, cancellationToken);

            // Pauta 61: con la copia ya en pantalla, la actualización
            // caducada o pedida al arrancar descarga detrás, sin
            // bloquear la entrada ni dejar pantalla de error.
            if (refreshInBackground)
            {
                SchedulePlaylistRefresh(active);
            }
            _logService.LogInfo("Tiempos", $"Lista lista para entrar en {ElapsedMilliseconds(loadStarted)} ms (sin esperar a la EPG).");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "No se pudo cargar la lista.";
            LogLoadFailed(ex);
            _logService.LogError("Lista", "No se pudo cargar la lista.", ex);
            // Como en el fallo de descarga: se permite reintentarlo en
            // la próxima entrada en una pestaña (pauta 46).
            _initialized = false;
        }
        finally
        {
            // Como en EnterTabAsync (pauta 59): la carga no termina
            // hasta que el refiltro asíncrono ha aplicado la lista
            // visible definitiva.
            await WaitForPendingFilterAsync();
            EndBusy();
        }
    }

    // Aplica una lista ya obtenida (caché o descarga) a la UI: crea
    // los items, reconstruye grupos y carruseles y deja la EPG
    // enriqueciéndose en segundo plano (pauta 58). La usan la carga
    // inicial y el refresco en segundo plano (pauta 61); en el
    // refresco no se resetea el grupo seleccionado si sigue existiendo,
    // porque el usuario ya está dentro de la app navegando.
    private async Task ApplyPlaylistAsync(
        SavedPlaylist active,
        Playlist playlist,
        bool resetGroup,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Uri> favourites = await _favouriteStore.GetAllAsync(cancellationToken);

        // Crear un ViewModel por canal (165.954 en la lista grande
        // de la pauta 58) es CPU puro: fuera del hilo de UI, con
        // los favoritos en un HashSet (antes un Any por canal). En
        // el hilo de UI solo se sustituye la lista ya creada.
        var favouriteUrls = favourites.Select(uri => uri.AbsoluteUri).ToHashSet(StringComparer.Ordinal);
        ICommand toggleFavourite = ToggleFavouriteCommand;
        ICommand showChannelInfo = ShowChannelInfoCommand;
        ICommand playInline = PlayInlineCommand;
        List<ChannelItemViewModel> items = await Task.Run(
            () => playlist.Channels
                .Select(channel => new ChannelItemViewModel(channel, toggleFavourite, showChannelInfo, playInline)
                {
                    IsFavourite = favouriteUrls.Contains(channel.StreamUrl.AbsoluteUri),
                })
                .ToList(),
            cancellationToken);
        _allChannels.Clear();
        _allChannels.AddRange(items);

        // La lista en memoria ya es la activa: se publica su id y su
        // nº de canales para que el contador de Ajustes se refresque
        // al cambiar de lista o recargar su contenido (pauta 66).
        ActivePlaylistId = active.Id;
        ChannelCount = _allChannels.Count;

        _channelsVersion++;
        _allGroupNames = playlist.Groups.ToList();
        RebuildGroupNames();

        // A newly loaded playlist always starts on "Todos", even when the
        // previously selected group is no longer in the list. En el
        // refresco en segundo plano se conserva el grupo si sigue ahí.
        if (resetGroup || !_allGroupNames.Contains(SelectedGroupName))
        {
            SelectedGroupName = AllGroupsLabel;
            SelectedGroup = null;
        }
        else
        {
            SelectedGroup = SelectedGroupName == AllGroupsLabel ? null : SelectedGroupName;
        }

        _logService.LogInfo("Lista", $"Lista cargada: {active.Name}, {_allChannels.Count} canales, {_allGroupNames.Count} grupos.");

        // La lista queda cacheada en memoria (_allChannels): al cambiar
        // de pestaña no se vuelve a descargar ni a parsear; solo se
        // relee el ajuste de visualización y se reaplica el filtro.
        await RefreshDisplaySettingsAsync(cancellationToken);
        await BuildHomeCarouselsAndSectionsAsync();

        // Pauta 58: la EPG ya no bloquea la entrada a la app; se
        // enriquece en segundo plano y los canales muestran su
        // programa cuando termina.
        ScheduleEpgEnrichment(active.Id);
    }

    // Política de refresco de la lista (pautas 53, 61 y 67): cada
    // lista guardada tiene su copia local; si hay copia de la lista
    // activa, se carga la copia y se entra sin esperar a descargar
    // nada (también al cambiar de lista activa), aunque la copia
    // supere el intervalo o «refrescar al arrancar» esté activado: en
    // esos casos la descarga se hace en segundo plano tras entrar y,
    // si falla, se sigue con la copia sin pantalla de error ni doble
    // carga al continuar. Solo se descarga bloqueando cuando no hay
    // copia de esa lista que mostrar o cuando el usuario fuerza el
    // refresco («Refrescar lista ahora»). Devuelve null solo cuando
    // no hay lista que mostrar (sin caché y descarga fallida); en ese
    // caso ErrorMessage ya está puesto y _initialized reseteado para
    // reintentarlo en la próxima pestaña (pauta 46).
    private async Task<(Playlist? Playlist, bool RefreshInBackground)> LoadPlaylistWithCacheAsync(SavedPlaylist active, bool forceRefresh, CancellationToken cancellationToken)
    {
        // Un intervalo guardado inválido (0 o negativo, p. ej. un valor
        // viejo) se trata como 1 h: nunca se queda en «siempre vigente»
        // ni en «siempre caducado» por un dato corrupto.
        int intervalHours = Math.Max(1, await _appSettingsStore.GetPlaylistRefreshIntervalHoursAsync(cancellationToken));
        bool refreshOnStartup = await _appSettingsStore.GetRefreshPlaylistOnStartupAsync(cancellationToken);
        CachedPlaylist? cache = await _playlistCacheStore.GetAsync(active.Url, cancellationToken);
        bool cacheMatches = cache?.Matches(active.Url) == true;
        bool stale = cacheMatches
            && _timeProvider.GetUtcNow() - cache!.LoadedAt >= TimeSpan.FromHours(intervalHours);

        if (cacheMatches && !forceRefresh)
        {
            _logService.LogInfo("Lista", $"Lista cacheada: {active.Name} (actualizada {cache!.LoadedAt:dd/MM/yyyy HH:mm}).");
            return (cache!.Playlist, stale || refreshOnStartup);
        }

        Result<Playlist> result = await _playlistService.LoadSavedAsync(active, cancellationToken);
        if (result.IsFailure || result.Value is null)
        {
            // La descarga bloqueante falló: sin copia no hay nada que
            // mostrar y se permite reintentarlo en la próxima entrada
            // en una pestaña (pauta 46). Con copia (refresco forzado)
            // se muestra el error pero se sigue con la copia y NO se
            // resetea _initialized: nada de volver a cargar lo mismo
            // al cambiar de sección (pauta 61).
            ErrorMessage = result.DomainError?.Message ?? "No se pudo cargar la lista.";
            if (cacheMatches)
            {
                _logService.LogWarning("Lista", $"No se pudo actualizar la lista activa ({active.Name}): {ErrorMessage}. Se usa la copia cacheada.");
                return (cache!.Playlist, false);
            }

            _logService.LogWarning("Lista", $"No se pudo cargar la lista activa ({active.Name}): {ErrorMessage}");
            _initialized = false;
            return (null, false);
        }

        Playlist playlist = result.Value;
        await _playlistCacheStore.SaveAsync(CachedPlaylist.For(active.Url, _timeProvider.GetUtcNow(), playlist), cancellationToken);
        return (playlist, false);
    }

    // Refresco de la lista en segundo plano (pauta 61): descarga la
    // lista activa sin bloquear la entrada, guarda la copia nueva y
    // la aplica si sigue siendo la activa. Si la descarga falla se
    // sigue con la copia local y el fallo solo va al registro: nunca
    // pantalla de error ni ErrorMessage por un refresco automático.
    private void SchedulePlaylistRefresh(SavedPlaylist active)
    {
        int sequence = ++_playlistRefreshSequence;
        Task task = RefreshPlaylistInBackgroundAsync(sequence, active);
        _pendingPlaylistRefreshTask = task;
        _ = SafeFireAndForget.RunAsync(task, _logger);
    }

    // Espera a que el último refresco en segundo plano haya terminado,
    // igual que WhenEpgEnrichedAsync.
    public async Task WhenPlaylistRefreshedAsync()
    {
        Task pending;
        do
        {
            pending = _pendingPlaylistRefreshTask;
            await pending;
        }
        while (!ReferenceEquals(pending, _pendingPlaylistRefreshTask));
    }

    private async Task RefreshPlaylistInBackgroundAsync(int sequence, SavedPlaylist active)
    {
        try
        {
            _logService.LogInfo("Lista", $"Actualizando la lista en segundo plano: {active.Name}.");
            Result<Playlist> result = await _playlistService.LoadSavedAsync(active, CancellationToken.None);
            if (result.IsFailure || result.Value is null)
            {
                _logService.LogWarning(
                    "Lista",
                    $"No se pudo actualizar la lista en segundo plano ({active.Name}): {result.DomainError?.Message ?? "No se pudo cargar la lista."}. Se sigue con la copia local.");
                return;
            }

            await _playlistCacheStore.SaveAsync(
                CachedPlaylist.For(active.Url, _timeProvider.GetUtcNow(), result.Value),
                CancellationToken.None);

            // Si mientras descargaba se recargó o se cambió de lista,
            // este refresco ya no vale: la copia guardada queda para
            // el próximo arranque y la UI no se toca.
            if (sequence != _playlistRefreshSequence)
            {
                return;
            }

            await ApplyPlaylistAsync(active, result.Value, resetGroup: false, CancellationToken.None);
            _logService.LogInfo("Lista", $"Lista actualizada en segundo plano: {active.Name}.");
        }
        catch (Exception ex)
        {
            _logService.LogWarning("Lista", $"La actualización en segundo plano falló ({active.Name}); se sigue con la copia local.", ex);
        }
    }

    // Carruseles de Inicio y secciones de Cine/Series (pauta 59): el
    // cálculo recorre toda la lista (casi 20.000 entradas en la lista
    // real) y antes bloqueaba el hilo de UI al cambiar de sección, con
    // el spinner sin pintar. Ahora se calcula fuera del hilo de UI
    // (Task.Run solo para el cálculo CPU puro, sin async dentro) sobre
    // una copia de la lista, y el resultado se aplica a las colecciones
    // observables al volver al hilo de UI. Quien llama ya ha activado
    // IsBusy y cedido el hilo (EnterTabAsync / LoadAsync), así el
    // overlay se pinta antes del trabajo pesado.
    private async Task BuildHomeCarouselsAndSectionsAsync()
    {
        var snapshot = _allChannels.ToList();
        bool hideSeparators = _hideSeparators;
        bool hideAdultContent = _hideAdultContent;
        bool groupChannels = _groupChannels;
        HomeSectionsResult result = await Task.Run(
            () => BuildHomeCarouselsAndSections(snapshot, hideSeparators, hideAdultContent, groupChannels));

        ApplyVariantAssignments(result.NowPlaying);
        NowPlayingItems.Clear();
        foreach (ChannelItemViewModel item in result.NowPlaying.Representatives.Take(20))
        {
            NowPlayingItems.Add(item);
        }

        TopMovies.Clear();
        foreach (ChannelItemViewModel item in result.TopMovies)
        {
            TopMovies.Add(item);
        }

        TopSeries.Clear();
        foreach (ChannelItemViewModel item in result.TopSeries)
        {
            TopSeries.Add(item);
        }

        MovieSections.Clear();
        foreach (ContentSection section in result.MovieSections)
        {
            MovieSections.Add(section);
        }

        SeriesGroups.Clear();
        foreach (SeriesGroup group in result.SeriesGroups)
        {
            SeriesGroups.Add(group);
        }

        OnPropertyChanged(nameof(HasNoMovieSections));
        OnPropertyChanged(nameof(HasNoSeriesGroups));
    }

    private static HomeSectionsResult BuildHomeCarouselsAndSections(
        List<ChannelItemViewModel> allChannels,
        bool hideSeparators,
        bool hideAdultContent,
        bool groupChannels)
    {
        var displayable = DisplayableItems(allChannels, hideSeparators, hideAdultContent).ToList();

        // «Ahora TV» con la misma agrupación de canales repetidos que
        // Canales (ChannelGrouping.GroupKey y el ajuste «Agrupar canales
        // repetidos»): "La 1 HD 1080" y "La 1 HD" son una sola tarjeta y
        // al clicar sale el popup de variantes, igual que en Canales.
        // Sin agrupación, cada variante sale suelta, como antes.
        var nowPlaying = displayable
            .Where(item => item.Channel.Kind is ContentKind.Live)
            .ToList();
        FilterResult groupedNowPlaying = groupChannels
            ? GroupItemsResult(nowPlaying)
            : UngroupItemsResult(nowPlaying);
        var movies = displayable.Where(item => item.Channel.Kind is ContentKind.Movie).ToList();
        var episodes = displayable.Where(item => item.Channel.Kind is ContentKind.Episode).ToList();
        return new HomeSectionsResult(
            groupedNowPlaying,
            movies.Take(10).ToList(),
            episodes.Take(10).ToList(),
            BuildMovieSections(movies),
            SeriesGrouping.GroupEpisodes(episodes.Select(item => item.Channel)).ToList());
    }

    private sealed record HomeSectionsResult(
        FilterResult NowPlaying,
        List<ChannelItemViewModel> TopMovies,
        List<ChannelItemViewModel> TopSeries,
        List<ContentSection> MovieSections,
        List<SeriesGroup> SeriesGroups);

    // Canales que se pueden mostrar en carruseles y secciones: con el
    // ajuste activado, los separadores quedan fuera de todas las listas
    // y también los grupos de contenido para adultos (pauta 40). La
    // copia de la lista permite calcularlo fuera del hilo de UI
    // (pauta 59) sin tocar la lista viva.
    private IEnumerable<ChannelItemViewModel> DisplayableItems() =>
        DisplayableItems(_allChannels.ToList(), _hideSeparators, _hideAdultContent);

    private static IEnumerable<ChannelItemViewModel> DisplayableItems(
        List<ChannelItemViewModel> allChannels,
        bool hideSeparators,
        bool hideAdultContent)
    {
        IEnumerable<ChannelItemViewModel> items = hideSeparators
            ? allChannels.Where(item => !ChannelSeparators.IsSeparator(item.Title))
            : allChannels;
        return hideAdultContent
            ? items.Where(item => !AdultContentFilter.IsAdultGroup(item.Group))
            : items;
    }

    // Slide de grupos (GroupNames): "Todos" primero y luego los grupos
    // de la lista; con el filtro de adultos activado, los grupos de
    // adultos no aparecen en el slide.
    private void RebuildGroupNames()
    {
        GroupNames.Clear();
        GroupNames.Add(AllGroupsLabel);
        foreach (string group in _allGroupNames)
        {
            if (_hideAdultContent && AdultContentFilter.IsAdultGroup(group))
            {
                continue;
            }

            GroupNames.Add(group);
        }
    }

    // Películas para el «Ver todo» de Cine: todas las de la lista o las
    // de un grupo, ordenadas alfabéticamente por título (sin distinguir
    // mayúsculas ni tildes). Comparte el filtrado de Canales: sin el
    // ajuste de separadores activado, los separadores quedan fuera. El
    // grupo es el nombre del grupo o "Todos" (null) para todas.
    public IReadOnlyList<ChannelItemViewModel> GetMoviesSorted(string? groupName)
    {
        IEnumerable<ChannelItemViewModel> query = DisplayableItems()
            .Where(item => item.Channel.Kind is ContentKind.Movie);
        if (!string.IsNullOrWhiteSpace(groupName) && groupName != AllGroupsLabel)
        {
            query = query.Where(item => item.Group == groupName);
        }

        return query.OrderBy(item => item.Title, TitleSorting.Comparer).ToList();
    }

    // Grupos que tienen al menos una película, en el orden de la lista
    // ("Todos" no se incluye aquí: lo añade quien muestra el Picker).
    public IReadOnlyList<string> MovieGroupNames() =>
        DisplayableItems()
            .Where(item => item.Channel.Kind is ContentKind.Movie)
            .Select(item => item.Group)
            .OfType<string>()
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(group => GroupNames.IndexOf(group))
            .ToList();

    private static List<ContentSection> BuildMovieSections(List<ChannelItemViewModel> items)
    {
        var sections = new List<ContentSection>();
        if (items.Count == 0)
        {
            return sections;
        }

        sections.Add(new ContentSection("Top 10", items.Take(10).ToList()));
        sections.Add(new ContentSection("Recientes", items.AsEnumerable().Reverse().Take(10).ToList()));
        foreach (string? group in items.Select(item => item.Group).Where(group => !string.IsNullOrWhiteSpace(group)).Distinct().Take(3))
        {
            sections.Add(new ContentSection(group!, items.Where(item => item.Group == group).ToList()));
        }

        return sections;
    }

    // Lanza el enriquecimiento EPG sin esperar (pauta 58) y guarda su
    // tarea para quien sí puede esperar (tests). Sin token de
    // cancelación: debe terminar aunque la splash ya haya dejado paso
    // a la app.
    private void ScheduleEpgEnrichment(string playlistId)
    {
        int sequence = ++_epgSequence;
        var items = _allChannels.ToList();
        Task task = EnrichEpgAsync(sequence, playlistId, items, CancellationToken.None);
        _pendingEpgTask = task;
        _ = SafeFireAndForget.RunAsync(task, _logger);
    }

    // Reaplica la EPG a los canales ya cargados sin recargar la lista:
    // lo llama Ajustes al cambiar de modo o refrescar la guía (pauta
    // 60), para que los programas antiguos no queden en pantalla y el
    // matching se regenere con la fuente nueva.
    public void ScheduleEpgRefresh()
    {
        if (ActivePlaylistId is not null)
        {
            ScheduleEpgEnrichment(ActivePlaylistId);
        }
    }

    // Espera a que el último enriquecimiento EPG en segundo plano haya
    // terminado (pauta 58), igual que WhenFilterAppliedAsync.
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

    // La EPG nunca rompe la carga de la lista: si no hay EPG, cada canal
    // explica en su texto que no hay EPG y dónde configurarla. Corre en
    // segundo plano (pauta 58): aplicar el programa a cada canal se
    // hace por tandas cediendo el hilo, para no congelar la UI ya
    // dentro de la app con listas de cientos de miles de canales.
    private async Task EnrichEpgAsync(
        int sequence,
        string playlistId,
        List<ChannelItemViewModel> items,
        CancellationToken cancellationToken)
    {
        long epgStarted = _timeProvider.GetTimestamp();
        try
        {
            // La fuente la resuelve EpgService según el modo (pauta
            // 60): por defecto, la derivada de la lista activa; custom,
            // la URL escrita. GetCachedGuideAsync solo devuelve la
            // guía si vino de esa fuente; si no hay guía de la fuente
            // actual se descarga, y si la fuente no está disponible
            // (sin lista Xtream o sin URL custom) no se descarga nada
            // y los canales quedan sin EPG.
            EpgGuide? guide = await _epgService.GetCachedGuideAsync(cancellationToken);
            if (guide is null)
            {
                Result<EpgGuide> loaded = await _epgService.RefreshAsync(cancellationToken);
                if (loaded is { IsSuccess: true, Value: not null })
                {
                    guide = loaded.Value;
                }
            }
            else
            {
                guide = await RefreshEpgIfExpiredAsync(guide, cancellationToken);
            }

            if (sequence != _epgSequence)
            {
                return;
            }

            // La guía queda en la caché en memoria de EpgService en
            // cuanto se carga, así la Guía la tiene sin esperar al
            // matching ni a aplicar el programa a todos los canales.
            if (guide is not null)
            {
                await LoadOrBuildMatchesAsync(sequence, playlistId, guide, items, cancellationToken);
                if (sequence != _epgSequence)
                {
                    return;
                }
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            for (int i = 0; i < items.Count; i++)
            {
                if (sequence != _epgSequence)
                {
                    return;
                }

                ApplyEpgToItem(items[i], guide, now);
                if (i % 1000 == 999)
                {
                    await Task.Yield();
                }
            }

            if (guide is null)
            {
                _logService.LogInfo("EPG", "Sin guía EPG para la lista.");
            }
            else
            {
                int withProgramme = items.Count(item => item.HasEpgProgramme);
                _logService.LogInfo("EPG", $"EPG aplicada: {withProgramme} de {items.Count} canales con programa en emisión.");
            }

            _logService.LogInfo("Tiempos", $"EPG en segundo plano terminada en {ElapsedMilliseconds(epgStarted)} ms.");
            await WriteEpgDiagnosticsAsync(items, guide, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogEpgFailed(ex);
            _logService.LogWarning("EPG", "No se pudo aplicar la EPG a la lista.", ex);
            for (int i = 0; i < items.Count; i++)
            {
                if (sequence != _epgSequence)
                {
                    return;
                }

                items[i].EpgStatusText = "Sin EPG — configúrala en Ajustes.";
                items[i].ShowEpgStatus = true;
                if (i % 1000 == 999)
                {
                    await Task.Yield();
                }
            }
        }
    }

    // Registro de diagnóstico del matching EPG: se reescribe en cada
    // enriquecimiento de la lista. Nunca rompe la carga: si escribir el
    // fichero falla, solo queda registrado en los logs.
    private async Task WriteEpgDiagnosticsAsync(
        List<ChannelItemViewModel> items,
        EpgGuide? guide,
        CancellationToken cancellationToken)
    {
        try
        {
            // El informe recorre todos los canales (pauta 59): cálculo
            // CPU puro fuera del hilo de UI, como el refiltro, sobre la
            // copia de canales y la guía de este enriquecimiento.
            string report = await Task.Run(() => BuildEpgDiagnosticsReport(items, guide));
            await _epgDiagnosticsStore.SaveAsync(report, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogEpgDiagnosticsFailed(ex);
        }
    }

    // "Con match" cuenta los canales que casan con un canal EPG (tengan o
    // no programa en emisión ahora mismo); "sin match", los que no casan
    // con ninguno. Solo se guarda el host de la fuente EPG, nunca la
    // URL: la derivada por defecto lleva credenciales (pauta 60).
    private string BuildEpgDiagnosticsReport(List<ChannelItemViewModel> items, EpgGuide? guide)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        string epgHost = guide?.SourceHost ?? "-";
        int epgChannelCount = guide?.ProgrammesByChannel.Count ?? 0;
        string loadedAt = guide is null
            ? "sin cargar"
            : guide.LoadedAt.ToString("yyyy-MM-dd HH:mm:ss UTC", CultureInfo.InvariantCulture);
        var matched = new List<(Channel Channel, string EpgChannelId)>();
        var unmatched = new List<Channel>();
        var conflicts = new List<(Channel Channel, string TvgIdChannelId, string TitleChannelId)>();
        foreach (Channel channel in items.Select(item => item.Channel))
        {
            string? epgChannelId = guide is null ? null : FindEpgChannelId(guide, channel);
            if (epgChannelId is null)
            {
                unmatched.Add(channel);
            }
            else
            {
                matched.Add((channel, epgChannelId));
            }

            if (guide is not null
                && FindTvgIdConflict(guide, channel) is { } conflict)
            {
                conflicts.Add((channel, conflict.TvgIdChannelId, conflict.TitleChannelId));
            }
        }

        var report = new StringBuilder();
        report.AppendLine("Registro EPG — Ami IPTV");
        report.Append("Fecha: ").AppendLine(now.ToString("yyyy-MM-dd HH:mm:ss UTC", CultureInfo.InvariantCulture));
        report.Append("EPG host: ").AppendLine(epgHost);
        report.Append("Guía cargada: ").AppendLine(loadedAt);
        report.Append("Canales con EPG: ").AppendLine(epgChannelCount.ToString(CultureInfo.InvariantCulture));
        report.Append("Canales de la lista: ").AppendLine(items.Count.ToString(CultureInfo.InvariantCulture));
        report.Append("Con match: ").AppendLine(matched.Count.ToString(CultureInfo.InvariantCulture));
        report.Append("Sin match: ").AppendLine(unmatched.Count.ToString(CultureInfo.InvariantCulture));
        report.Append("Conflictos tvg-id vs título: ").AppendLine(conflicts.Count.ToString(CultureInfo.InvariantCulture));
        report.AppendLine();
        report.AppendLine("Ejemplos con match (título | tvg-id | slug | canal EPG):");
        foreach ((Channel channel, string epgChannelId) in matched.Take(10))
        {
            report.Append("- ").Append(channel.Title).Append(" | ").Append(channel.TvgId ?? "-")
                .Append(" | ").Append(SlugKey(channel.Title)).Append(" | ").AppendLine(epgChannelId);
        }

        report.AppendLine();
        report.AppendLine("Sin match (máx. 50) (título | tvg-id | slug):");
        foreach (Channel channel in unmatched.Take(50))
        {
            report.Append("- ").Append(channel.Title).Append(" | ").Append(channel.TvgId ?? "-")
                .Append(" | ").AppendLine(SlugKey(channel.Title));
        }

        report.AppendLine();
        report.AppendLine("Conflictos (máx. 20) (título | tvg-id | canal EPG del tvg-id | canal EPG del título):");
        foreach ((Channel channel, string tvgIdChannelId, string titleChannelId) in conflicts.Take(20))
        {
            report.Append("- ").Append(channel.Title).Append(" | ").Append(channel.TvgId ?? "-")
                .Append(" | ").Append(tvgIdChannelId).Append(" | ").AppendLine(titleChannelId);
        }

        return report.ToString();
    }

    // Refresco automático por periodicidad: si la guía guardada es más
    // antigua que el intervalo configurado en Ajustes (24 h por defecto),
    // se descarga de nuevo. En segundo plano (pauta 58): la descarga ya
    // no bloquea la entrada a la app. Si el refresco falla, se sigue
    // con la guía guardada.
    private async Task<EpgGuide> RefreshEpgIfExpiredAsync(EpgGuide guide, CancellationToken cancellationToken)
    {
        int intervalHours = await _appSettingsStore.GetEpgRefreshIntervalHoursAsync(cancellationToken);
        if (intervalHours <= 0)
        {
            intervalHours = IAppSettingsStore.DefaultEpgRefreshIntervalHours;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (guide.LoadedAt.AddHours(intervalHours) > now)
        {
            return guide;
        }

        Result<EpgGuide> refreshed = await _epgService.RefreshAsync(cancellationToken);
        if (refreshed is { IsSuccess: true, Value: not null })
        {
            return refreshed.Value;
        }

        LogEpgRefreshFailed(refreshed.DomainError?.Message ?? "No se pudo refrescar la guía.");
        return guide;
    }

    // Matching persistido: si hay un matching guardado para esta lista,
    // esta guía y esta fuente EPG, se usa tal cual; si cambia la lista,
    // la EPG o la fuente (modo o lista activa, pauta 60), se regenera
    // con el matching directo + slug y se guarda en local. La
    // regeneración recorre todos los canales: CPU puro fuera del hilo
    // de UI (pauta 58), sobre la copia de este enriquecimiento.
    private async Task LoadOrBuildMatchesAsync(
        int sequence,
        string playlistId,
        EpgGuide guide,
        List<ChannelItemViewModel> items,
        CancellationToken cancellationToken)
    {
        EpgMatchSet? saved = await _epgMatchStore.GetAsync(cancellationToken);
        if (saved is not null
            && saved.PlaylistId == playlistId
            && saved.EpgLoadedAt == guide.LoadedAt
            && string.Equals(saved.SourceHash, guide.SourceHash, StringComparison.Ordinal))
        {
            if (sequence == _epgSequence)
            {
                _epgMatches = saved.Matches.ToDictionary(
                    match => match.StreamUrl,
                    match => match.EpgChannelId,
                    StringComparer.Ordinal);
                _epgMatchesLoadedAt = guide.LoadedAt;
                _epgMatchesSourceHash = guide.SourceHash;
            }

            return;
        }

        Dictionary<string, string> matches = await Task.Run(
            () =>
            {
                var built = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (Channel channel in items.Select(item => item.Channel))
                {
                    string? epgChannelId = FindEpgChannelId(guide, channel);
                    if (epgChannelId is not null)
                    {
                        built[channel.StreamUrl.AbsoluteUri] = epgChannelId;
                    }
                }

                return built;
            },
            cancellationToken);
        if (sequence != _epgSequence)
        {
            return;
        }

        _epgMatches = matches;
        _epgMatchesLoadedAt = guide.LoadedAt;
        _epgMatchesSourceHash = guide.SourceHash;
        await _epgMatchStore.SaveAsync(
            new EpgMatchSet(
                playlistId,
                guide.LoadedAt,
                matches.Select(pair => new EpgChannelMatch(pair.Key, pair.Value)).ToList(),
                guide.SourceHash),
            cancellationToken);
    }

    // Programas de un canal usando el matching persistido cuando vale para
    // esta guía; si no, el matching completo (directo + slug).
    public IReadOnlyList<EpgProgramme> FindProgrammesFor(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        if (_epgMatches is not null
            && _epgMatchesLoadedAt == guide.LoadedAt
            && string.Equals(_epgMatchesSourceHash, guide.SourceHash, StringComparison.Ordinal)
            && _epgMatches.TryGetValue(channel.StreamUrl.AbsoluteUri, out string? epgChannelId)
            && guide.HasChannel(epgChannelId))
        {
            return guide.GetProgrammes(epgChannelId);
        }

        return FindProgrammes(guide, channel);
    }

    private void ApplyEpgToItem(ChannelItemViewModel item, EpgGuide? guide, DateTimeOffset now)
    {
        if (guide is null)
        {
            item.CurrentProgrammeTitle = null;
            item.EpgProgress = 0;
            item.HasEpgProgramme = false;
            item.EpgIconUrl = null;
            item.EpgStatusText = "Sin EPG — configúrala en Ajustes.";
            item.ShowEpgStatus = true;
            return;
        }

        EpgProgramme? programme = FindCurrentProgramme(item, guide, now);
        if (programme is null)
        {
            item.CurrentProgrammeTitle = null;
            item.EpgProgress = 0;
            item.HasEpgProgramme = false;
            item.EpgIconUrl = null;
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

    private EpgProgramme? FindCurrentProgramme(ChannelItemViewModel item, EpgGuide guide, DateTimeOffset now)
    {
        IReadOnlyList<EpgProgramme> programmes = FindProgrammesFor(guide, item.Channel);
        return programmes.FirstOrDefault(programme => programme.IsLiveAt(now));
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
    // (exacto/prefijo o slug) y por el id EPG del nombre del fichero del
    // tvg-logo ("LA1.es.png"). El tvg-id está vacío en la inmensa mayoría
    // de la lista, así que el fallback por título/logo es imprescindible.
    // Si el tvg-id casa con un canal EPG y el título con otro distinto
    // (hay tvg-ids erróneos en la lista), gana el título.
    public static string? FindEpgChannelId(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        string? tvgIdChannelId = FindTvgIdChannelId(guide, channel);
        string? titleChannelId = FindTitleChannelId(guide, channel);
        if (tvgIdChannelId is not null && titleChannelId is not null && tvgIdChannelId != titleChannelId)
        {
            return titleChannelId;
        }

        return tvgIdChannelId ?? titleChannelId ?? FindLogoChannelId(guide, channel);
    }

    // Conflicto tvg-id vs título: ambos casan, con canales EPG distintos.
    // Se deja constancia en el registro de diagnóstico; el título gana.
    public static (string TvgIdChannelId, string TitleChannelId)? FindTvgIdConflict(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        string? tvgIdChannelId = FindTvgIdChannelId(guide, channel);
        string? titleChannelId = FindTitleChannelId(guide, channel);
        return tvgIdChannelId is not null && titleChannelId is not null && tvgIdChannelId != titleChannelId
            ? (tvgIdChannelId, titleChannelId)
            : null;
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

        EpgSlugIndex index = SlugIndexes.GetValue(guide, static guide => new EpgSlugIndex(guide));
        string slug = StripQualitySuffix(SlugKey(channel.TvgId));
        return !string.IsNullOrWhiteSpace(slug) && index.BySlug.TryGetValue(slug, out string? channelId)
            ? channelId
            : null;
    }

    // Canal EPG que casa con el título del canal (exacto, prefijo o slug
    // por tokens), o null si no casa con ninguno.
    public static string? FindTitleChannelId(EpgGuide guide, Channel channel)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(channel);
        string? title = NormalizeKey(channel.Title);
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        foreach (string key in guide.ProgrammesByChannel.Keys)
        {
            if (key == title || (key.Length >= 3 && title.StartsWith(key, StringComparison.Ordinal)) || (title.Length >= 3 && key.StartsWith(title, StringComparison.Ordinal)))
            {
                return key;
            }
        }

        EpgSlugIndex index = SlugIndexes.GetValue(guide, static guide => new EpgSlugIndex(guide));
        string slug = StripQualitySuffix(SlugKey(channel.Title));
        return !string.IsNullOrWhiteSpace(slug) && index.BySlug.TryGetValue(slug, out string? channelId)
            ? channelId
            : null;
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

        string normalized = NormalizeKey(logoId)!;
        return guide.HasChannel(normalized) ? normalized : null;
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

    private static readonly ConditionalWeakTable<EpgGuide, EpgSlugIndex> SlugIndexes = new();

    // Índice slug -> id de canal EPG, calculado una vez por guía. La clave
    // es el slug del id del canal EPG sin el sufijo de calidad ("antena3hd"
    // y "antena3" apuntan al mismo canal).
    private sealed class EpgSlugIndex
    {
        public EpgSlugIndex(EpgGuide guide)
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
        }

        public Dictionary<string, string> BySlug { get; }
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
            // Las películas no muestran el popup de EPG: abren su ficha
            // (MovieDetailPage), igual que en «Ver todo» de Cine.
            if (item.Channel.Kind is ContentKind.Movie)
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

            // El coordinador para el reproductor a pantalla completa antes
            // de arrancar el de línea; el manejador del evento aplica la
            // fuente al reproductor en línea.
            _logService.LogInfo("Reproducción", $"Reproducir canal en línea: {toPlay.Title}.");
            _playbackCoordinator.Play(PlaybackTarget.Inline, toPlay);
            ErrorMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = PlayerViewModel.PlaybackErrorMessage;
            LogPlayChannelFailed(ex);
            _logService.LogError("Reproducción", $"No se pudo reproducir el canal en línea: {item.Title}.", ex);
        }
    }

    // Pausa del ciclo de vida (HomePage.OnDisappearing): el canal se
    // conserva para reanudarlo al volver a Inicio.
    public void PauseInline() => _playbackCoordinator.Pause(PlaybackTarget.Inline);

    // Los controles nativos del reproductor en línea han cambiado su
    // playWhenReady (pauta 55): se sincroniza el coordinador, que era
    // el que no se enteraba de la pausa/play de los botones del
    // PlayerView y acababa desincronizado del ExoPlayer real.
    public void ReportInlineNativePlaybackState(bool playWhenReady) =>
        _playbackCoordinator.ReportNativePlaybackState(PlaybackTarget.Inline, playWhenReady);

    // Reanudación del ciclo de vida (HomePage.OnAppearing): devuelve true
    // cuando hay un canal que reanudar, para que la página llame a Play()
    // sobre el reproductor en línea.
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

    // Aplica el estado del coordinador al reproductor en línea: si otro
    // reproductor ha tomado el relevo (o se ha hecho stop), la fuente se
    // vacía y el reproductor se para; si este es el activo y está
    // sonando, se asegura la fuente del canal actual. En pausa se
    // conserva la fuente para reanudar desde la posición. La fuente es
    // la URL del stream como string: asignarla nunca lanza, así que la
    // cadena síncrona PlaybackChanged no puede reventar con el
    // NullReferenceException del primer play a pantalla completa
    // (pauta 52, antes MediaSource.FromUri del toolkit).
    private void OnPlaybackChanged(object? sender, EventArgs e)
    {
        // Si algo está sonando, un error de reproducción anterior ya es
        // obsoleto: se limpia para que no se quede fijo en pantalla.
        if (_playbackCoordinator.IsPlaying && _playbackCoordinator.CurrentChannel is not null)
        {
            ErrorMessage = null;
        }

        // El estado se aplica al reproductor nativo antes que la fuente
        // (pauta 55): al pausar o al tomar el relevo pantalla completa,
        // InlineIsPlaying=false pausa el ExoPlayer en línea en el acto;
        // al reproducir, true lo arranca cuando la fuente se asigne.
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
            // En pausa se conserva la fuente para reanudar desde la
            // posición; el sonido ya lo ha parado InlineIsPlaying=false.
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
    private void SetFavouriteKind(ContentKind kind) => FavouriteKind = kind;

    [RelayCommand]
    private async Task SelectGroupNameAsync(string groupName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SelectedGroupName = groupName;
        await WaitForPendingFilterAsync();
    }

    // Spinner con contador (pauta 59): ver _busyCount. BeginBusy se
    // llama en el hilo de UI antes de cederlo, para que el overlay se
    // pinte antes del trabajo pesado.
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

    // Espera a que el último refiltro lanzado haya aplicado su
    // resultado (pauta 59). Público para que los tests puedan esperar
    // el nuevo contrato asíncrono tras cambiar grupo o búsqueda, igual
    // que ApplyFilterAsync en SeriesListViewModel.
    public Task WhenFilterAppliedAsync() => WaitForPendingFilterAsync();

    private async Task WaitForPendingFilterAsync()
    {
        Task pending;
        do
        {
            pending = _pendingFilterTask;
            await pending;
        }
        while (!ReferenceEquals(pending, _pendingFilterTask));
    }

    // Lanza el refiltro sin esperar (cambios de propiedad, que no
    // pueden await): el fallo queda registrado por SafeFireAndForget y
    // la tarea queda en _pendingFilterTask para quien sí puede esperar
    // (entrada en sección, carga de la lista, tests).
    private void ScheduleApplyFilter(FilterApplyMode mode) =>
        _ = SafeFireAndForget.RunAsync(ApplyFilterAsync(mode), _logger);

    // Aplica el filtro a la lista cacheada en memoria, sin volver a
    // descargar ni parsear nada (pauta 59). Antes era síncrono: con la
    // lista real (casi 20.000 entradas) el refiltro bloqueaba el hilo
    // de UI, IsBusy se activaba pero el overlay nunca llegaba a
    // pintarse y la UI no respondía sin informar de que cargaba.
    // Ahora IsBusy se activa en el acto, se cede el hilo para que el
    // spinner se pinte, el cálculo (filtrar + agrupar) corre fuera del
    // hilo de UI con Task.Run solo para el cálculo CPU puro sobre una
    // copia de la lista, y el resultado se aplica a VisibleChannels al
    // volver al hilo de UI. Si llega otro cambio mientras se calcula,
    // el resultado viejo se descarta por número de secuencia. Si la
    // firma del filtro no ha cambiado desde la última aplicación y no
    // hay refiltro en curso, no reconstruye VisibleChannels.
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
        var snapshot = new FilterSnapshot(signature, _allChannels.ToList());
        BeginBusy();
        Task task = RebuildVisibleChannelsAsync(sequence, snapshot);
        _pendingFilterTask = task;
        return task;
    }

    private async Task RebuildVisibleChannelsAsync(int sequence, FilterSnapshot snapshot)
    {
        try
        {
            // Cede el hilo de UI con IsBusy ya activo para que el
            // overlay se pinte antes del cálculo (pauta 59).
            await Task.Yield();
            FilterResult result = await Task.Run(() => BuildFilteredItems(snapshot));
            if (sequence != _filterSequence)
            {
                // Otro cambio de filtro ha llegado mientras se
                // calculaba: este resultado ya no es el pedido.
                return;
            }

            ApplyFilterResult(snapshot.Signature, result);
        }
        finally
        {
            EndBusy();
        }
    }

    // Aplica el resultado del refiltro en el hilo de UI: variantes de
    // cada representante, lista cacheada y primera página visible.
    private void ApplyFilterResult(FilterSignature signature, FilterResult result)
    {
        ApplyVariantAssignments(result);
        _filteredItems = result.Representatives;
        _lastAppliedSignature = signature;
        _visibleItemCount = Math.Min(VisiblePageSize, _filteredItems.Count);
        VisibleChannels.Clear();
        foreach (ChannelItemViewModel item in _filteredItems.Take(_visibleItemCount))
        {
            VisibleChannels.Add(item);
        }
    }

    private static void ApplyVariantAssignments(FilterResult result)
    {
        foreach ((ChannelItemViewModel item, IReadOnlyList<ChannelItemViewModel>? variants) in result.VariantAssignments)
        {
            item.Variants = variants;
        }
    }

    // Copia de la lista y firma del filtro en el momento del cambio:
    // el cálculo fuera del hilo de UI trabaja sobre la copia y no toca
    // ni la lista viva ni las propiedades del ViewModel.
    private sealed record FilterSnapshot(FilterSignature Signature, List<ChannelItemViewModel> Items);

    // Resultado del cálculo de filtrado/agrupación: representantes en
    // orden y qué Variants lleva cada elemento. Las asignaciones se
    // aplican en el hilo de UI (ApplyVariantAssignments), no durante
    // el cálculo, para no mutar los items desde otro hilo.
    private sealed record FilterResult(
        List<ChannelItemViewModel> Representatives,
        List<(ChannelItemViewModel Item, IReadOnlyList<ChannelItemViewModel>? Variants)> VariantAssignments);

    // Firma de todo lo que determina la lista visible: el filtro, los
    // ajustes de visualización y la versión de la lista cargada.
    private FilterSignature BuildFilterSignature() => new(
        FilterKind,
        ShowFavouritesOnly,
        FavouriteKind,
        SelectedGroup,
        SearchText,
        _hideSeparators,
        _groupChannels,
        _hideAdultContent,
        _channelsVersion);

    // Lista completa filtrada (y agrupada, si aplica): queda cacheada en
    // memoria y VisibleChannels solo muestra sus primeras páginas.
    // Cálculo CPU puro sobre la copia: corre fuera del hilo de UI
    // (pauta 59) y no muta ningún item.
    private static FilterResult BuildFilteredItems(FilterSnapshot snapshot)
    {
        FilterSignature signature = snapshot.Signature;
        IEnumerable<ChannelItemViewModel> query = snapshot.Items;

        if (signature.FilterKind is not null)
        {
            query = query.Where(item => item.Channel.Kind == signature.FilterKind.Value);
        }

        if (signature.ShowFavouritesOnly)
        {
            query = query.Where(item => item.IsFavourite);
            if (signature.FavouriteKind is not null)
            {
                query = query.Where(item => item.Channel.Kind == signature.FavouriteKind.Value);
            }
        }

        if (!string.IsNullOrWhiteSpace(signature.SelectedGroup))
        {
            query = query.Where(item => item.Group == signature.SelectedGroup);
        }

        if (!string.IsNullOrWhiteSpace(signature.SearchText))
        {
            query = query.Where(item => item.Title.Contains(signature.SearchText, StringComparison.OrdinalIgnoreCase));
        }

        if (signature.HideSeparators)
        {
            query = query.Where(item => !ChannelSeparators.IsSeparator(item.Title));
        }

        if (signature.HideAdultContent)
        {
            query = query.Where(item => !AdultContentFilter.IsAdultGroup(item.Group));
        }

        var filtered = query.ToList();
        return signature.GroupChannels ? GroupItemsResult(filtered) : UngroupItemsResult(filtered);
    }

    // Un elemento por grupo de canales repetidos: el representante es la
    // primera variante y guarda todas las variantes para el popup.
    private static FilterResult GroupItemsResult(List<ChannelItemViewModel> items)
    {
        var groups = new Dictionary<string, List<ChannelItemViewModel>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (ChannelItemViewModel item in items)
        {
            string key = ChannelGrouping.GroupKey(item.Channel);
            if (!groups.TryGetValue(key, out List<ChannelItemViewModel>? group))
            {
                group = [];
                groups[key] = group;
                order.Add(key);
            }

            group.Add(item);
        }

        var representatives = new List<ChannelItemViewModel>(order.Count);
        var assignments = new List<(ChannelItemViewModel, IReadOnlyList<ChannelItemViewModel>?)>(items.Count);
        foreach (string key in order)
        {
            List<ChannelItemViewModel> group = groups[key];
            ChannelItemViewModel representative = group[0];
            assignments.Add((representative, group.Count > 1 ? group : null));
            for (int i = 1; i < group.Count; i++)
            {
                assignments.Add((group[i], null));
            }

            representatives.Add(representative);
        }

        return new FilterResult(representatives, assignments);
    }

    // Sin agrupación, todos los canales sueltos y sin variantes
    // pendientes de una agrupación anterior.
    private static FilterResult UngroupItemsResult(List<ChannelItemViewModel> items)
    {
        var assignments = new List<(ChannelItemViewModel, IReadOnlyList<ChannelItemViewModel>?)>(items.Count);
        foreach (ChannelItemViewModel item in items)
        {
            assignments.Add((item, null));
        }

        return new FilterResult(items, assignments);
    }

    // Siguiente página de 20 elementos al hacer scroll (CollectionView:
    // RemainingItemsThresholdReachedCommand). No-op cuando ya está todo.
    [RelayCommand]
    private void LoadMore()
    {
        if (_visibleItemCount >= _filteredItems.Count)
        {
            return;
        }

        int nextCount = Math.Min(_visibleItemCount + VisiblePageSize, _filteredItems.Count);
        for (int i = _visibleItemCount; i < nextCount; i++)
        {
            VisibleChannels.Add(_filteredItems[i]);
        }

        _visibleItemCount = nextCount;
    }

    // Relee los ajustes de visualización (separadores, agrupación y
    // contenido para adultos) y, si han cambiado desde la última
    // lectura, reaplica el filtro. Devuelve true cuando algún ajuste
    // cambió. Si el grupo seleccionado es de adultos y el filtro se
    // acaba de activar, se vuelve a "Todos" para no dejar un grupo
    // oculto seleccionado.
    private async Task<bool> RefreshDisplaySettingsAsync(CancellationToken cancellationToken)
    {
        bool hideSeparators = await _appSettingsStore.GetHideSeparatorsAsync(cancellationToken);
        bool groupChannels = await _appSettingsStore.GetGroupChannelsAsync(cancellationToken);
        bool hideAdultContent = await _appSettingsStore.GetHideAdultContentAsync(cancellationToken);
        bool changed = hideSeparators != _hideSeparators || groupChannels != _groupChannels || hideAdultContent != _hideAdultContent;
        if (hideAdultContent != _hideAdultContent)
        {
            _logService.LogInfo("Lista", hideAdultContent ? "Filtro de adultos activado." : "Filtro de adultos desactivado.");
        }

        _hideSeparators = hideSeparators;
        _groupChannels = groupChannels;
        _hideAdultContent = hideAdultContent;
        if (changed)
        {
            RebuildGroupNames();
            if (_hideAdultContent && AdultContentFilter.IsAdultGroup(SelectedGroupName))
            {
                SelectedGroupName = AllGroupsLabel;
            }

            await ApplyFilterAsync(FilterApplyMode.Force);
        }
        else
        {
            await ApplyFilterAsync(FilterApplyMode.SkipIfUnchanged);
        }

        return changed;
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
            LogPlayChannelFailed(ex);
            _logService.LogError("Reproducción", $"No se pudo reproducir el canal a pantalla completa: {channel.Title}.", ex);
        }
        finally
        {
            _navigatingToPlayer = false;
        }
    }

    // Con más de una variante, el usuario elige cuál reproducir; con una
    // sola, se reproduce directo sin popup; si cancela, no se reproduce.
    private async Task<ChannelItemViewModel?> ResolveVariantAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        if (channel.Variants is not { Count: > 1 } variants)
        {
            return channel;
        }

        var variantChannels = variants
            .Select(item => item.Channel)
            .ToList();
        Channel? chosen = await _variantPicker.PickVariantAsync(variantChannels, cancellationToken);
        return chosen is null ? null : variants.First(item => item.Channel == chosen);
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
            }
            else
            {
                await _favouriteStore.AddAsync(channel.Channel.StreamUrl, cancellationToken);
                channel.IsFavourite = true;
            }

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

    // Ruta al detalle de una serie, con su clave como parámetro. Se
    // prueba sin navegar: Shell.Current no existe en los tests. La ruta
    // va por nombre, nunca por tipo de página: los ViewModels se
    // compilan enlazados en el proyecto de tests, sin el ensamblado
    // de las vistas.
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

    partial void OnSelectedSeriesGroupChanged(SeriesGroup? value)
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

    partial void OnFilterKindChanged(ContentKind? value) => ScheduleApplyFilter(FilterApplyMode.SkipIfUnchanged);

    partial void OnFavouriteKindChanged(ContentKind? value) => ScheduleApplyFilter(FilterApplyMode.SkipIfUnchanged);

    partial void OnInlineChannelChanged(ChannelItemViewModel? value)
    {
        OnPropertyChanged(nameof(HasInlineChannel));
        OnPropertyChanged(nameof(HasNoInlineChannel));
    }

    // Firma del filtro aplicado: todo lo que determina la lista visible.
    private sealed record FilterSignature(
        ContentKind? FilterKind,
        bool ShowFavouritesOnly,
        ContentKind? FavouriteKind,
        string? SelectedGroup,
        string SearchText,
        bool HideSeparators,
        bool GroupChannels,
        bool HideAdultContent,
        int ChannelsVersion);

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
}
