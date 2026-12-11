using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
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
    private string? _lastEpgUrl;
    private EpgGuide? _epgGuide;

    // Matching persistido canal -> canal EPG (por URL de stream), con la
    // fecha de la guía para la que se calculó. Null si aún no se ha
    // cargado/regenerado en esta sesión.
    private Dictionary<string, string>? _epgMatches;
    private DateTimeOffset _epgMatchesLoadedAt;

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
                BuildHomeCarousels();
                BuildSections();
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
                BuildHomeCarousels();
                BuildSections();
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
                BuildHomeCarousels();
                BuildSections();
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
                BuildHomeCarousels();
                BuildSections();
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
                BuildHomeCarousels();
                BuildSections();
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
        IsBusy = true;
        try
        {
            await Task.Yield();
            await prepare(cancellationToken);
            await InitializeAsync(cancellationToken);
        }
        finally
        {
            IsBusy = false;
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

        ApplyFilter();
    }

    private Task<bool> ShouldResetFiltersAsync(CancellationToken cancellationToken) =>
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(cancellationToken);

    [RelayCommand]
    private async Task LoadAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        IsBusy = true;
        ErrorMessage = null;
        HasNoPlaylist = false;

        try
        {
            SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);
            if (active is null)
            {
                HasNoPlaylist = true;
                _logService.LogInfo("Lista", "Sin lista activa guardada.");
                return;
            }

            // La lista puede venir de la caché local o de la descarga,
            // según la política de refresco (pauta 53). Null solo cuando
            // no hay lista que mostrar: sin caché y descarga fallida; en
            // ese caso ErrorMessage ya está puesto y _initialized reseteado
            // para reintentarlo en la próxima entrada en una pestaña.
            Playlist? playlist = await LoadPlaylistWithCacheAsync(active, forceRefresh, cancellationToken);
            if (playlist is null)
            {
                return;
            }

            _lastEpgUrl = playlist.EpgUrl;
            IReadOnlyList<Uri> favourites = await _favouriteStore.GetAllAsync(cancellationToken);
            _allChannels.Clear();
            foreach (Channel channel in playlist.Channels)
            {
                var item = new ChannelItemViewModel(channel, ToggleFavouriteCommand, ShowChannelInfoCommand, PlayInlineCommand)
                {
                    IsFavourite = favourites.Any(uri => uri.AbsoluteUri == channel.StreamUrl.AbsoluteUri),
                };
                _allChannels.Add(item);
            }

            _channelsVersion++;
            _allGroupNames = playlist.Groups.ToList();
            RebuildGroupNames();

            // A newly loaded playlist always starts on "Todos", even when the
            // previously selected group is no longer in the list.
            SelectedGroupName = AllGroupsLabel;
            SelectedGroup = null;
            _logService.LogInfo("Lista", $"Lista cargada: {active.Name}, {_allChannels.Count} canales, {_allGroupNames.Count} grupos.");

            // La lista queda cacheada en memoria (_allChannels): al cambiar
            // de pestaña no se vuelve a descargar ni a parsear; solo se
            // relee el ajuste de visualización y se reaplica el filtro.
            await RefreshDisplaySettingsAsync(cancellationToken);
            BuildHomeCarousels();
            BuildSections();
            await EnrichEpgAsync(active.Id, cancellationToken);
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
            IsBusy = false;
        }
    }

    // Política de refresco de la lista (pauta 53): la lista activa queda
    // cacheada en local con su fecha de carga. Se descarga solo si se
    // fuerza el refresco, si el ajuste «refrescar al arrancar» está
    // activado, si no hay caché para esta lista o si la caché es más
    // antigua que el intervalo de Ajustes (5 h por defecto); si no, se
    // usa la cacheada. Si la descarga falla y hay caché para esta lista,
    // se usa la caché y se muestra el error en español como hasta ahora,
    // sin reventar el arranque; _initialized se resetea para reintentarlo
    // en la próxima entrada en una pestaña (pauta 46). Devuelve null solo
    // cuando no hay lista que mostrar (sin caché y descarga fallida); en
    // ese caso ErrorMessage ya está puesto.
    private async Task<Playlist?> LoadPlaylistWithCacheAsync(SavedPlaylist active, bool forceRefresh, CancellationToken cancellationToken)
    {
        // Un intervalo guardado inválido (0 o negativo, p. ej. un valor
        // viejo) se trata como 1 h: nunca se queda en «siempre vigente»
        // ni en «siempre caducado» por un dato corrupto.
        int intervalHours = Math.Max(1, await _appSettingsStore.GetPlaylistRefreshIntervalHoursAsync(cancellationToken));
        bool refreshOnStartup = await _appSettingsStore.GetRefreshPlaylistOnStartupAsync(cancellationToken);
        CachedPlaylist? cache = await _playlistCacheStore.GetAsync(cancellationToken);
        bool cacheMatches = cache?.Matches(active.Url) == true;
        bool stale = !cacheMatches
            || _timeProvider.GetUtcNow() - cache!.LoadedAt >= TimeSpan.FromHours(intervalHours);
        bool shouldDownload = forceRefresh || refreshOnStartup || stale;

        if (!shouldDownload && cacheMatches)
        {
            _logService.LogInfo("Lista", $"Lista cacheada: {active.Name} (actualizada {cache!.LoadedAt:dd/MM/yyyy HH:mm}).");
            return cache!.Playlist;
        }

        Result<Playlist> result = await _playlistService.LoadSavedAsync(active, cancellationToken);
        if (result.IsFailure || result.Value is null)
        {
            // La carga falló (p. ej. un fallo transitorio de red): el
            // error es el mismo que hasta ahora.
            ErrorMessage = result.DomainError?.Message ?? "No se pudo cargar la lista.";
            if (cacheMatches)
            {
                _logService.LogWarning("Lista", $"No se pudo actualizar la lista activa ({active.Name}): {ErrorMessage}. Se usa la copia cacheada.");
            }
            else
            {
                _logService.LogWarning("Lista", $"No se pudo cargar la lista activa ({active.Name}): {ErrorMessage}");
            }

            // Se permite reintentarlo en la próxima entrada en una
            // pestaña, en vez de quedarse vacía para siempre en esta
            // sesión (pauta 46). Con caché, el reintento usa la copia
            // cacheada hasta que la descarga vuelva a funcionar.
            _initialized = false;
            return cacheMatches ? cache!.Playlist : null;
        }

        Playlist playlist = result.Value;
        await _playlistCacheStore.SaveAsync(CachedPlaylist.For(active.Url, _timeProvider.GetUtcNow(), playlist), cancellationToken);
        return playlist;
    }

    private void BuildHomeCarousels()
    {
        // «Ahora TV» con la misma agrupación de canales repetidos que
        // Canales (ChannelGrouping.GroupKey y el ajuste «Agrupar canales
        // repetidos»): "La 1 HD 1080" y "La 1 HD" son una sola tarjeta y
        // al clicar sale el popup de variantes, igual que en Canales.
        // Sin agrupación, cada variante sale suelta, como antes.
        var nowPlaying = DisplayableItems()
            .Where(item => item.Channel.Kind is ContentKind.Live)
            .ToList();
        nowPlaying = _groupChannels ? GroupItems(nowPlaying) : UngroupItems(nowPlaying);
        NowPlayingItems.Clear();
        foreach (ChannelItemViewModel item in nowPlaying.Take(20))
        {
            NowPlayingItems.Add(item);
        }

        TopMovies.Clear();
        foreach (ChannelItemViewModel item in DisplayableItems().Where(item => item.Channel.Kind is ContentKind.Movie).Take(10))
        {
            TopMovies.Add(item);
        }

        TopSeries.Clear();
        foreach (ChannelItemViewModel item in DisplayableItems().Where(item => item.Channel.Kind is ContentKind.Episode).Take(10))
        {
            TopSeries.Add(item);
        }
    }

    private void BuildSections()
    {
        MovieSections.Clear();
        AddSections(MovieSections, DisplayableItems().Where(item => item.Channel.Kind is ContentKind.Movie).ToList());
        SeriesGroups.Clear();
        foreach (SeriesGroup group in SeriesGrouping.GroupEpisodes(
            DisplayableItems().Where(item => item.Channel.Kind is ContentKind.Episode).Select(item => item.Channel)))
        {
            SeriesGroups.Add(group);
        }

        OnPropertyChanged(nameof(HasNoMovieSections));
        OnPropertyChanged(nameof(HasNoSeriesGroups));
    }

    // Canales que se pueden mostrar en carruseles y secciones: con el
    // ajuste activado, los separadores quedan fuera de todas las listas
    // y también los grupos de contenido para adultos (pauta 40).
    private IEnumerable<ChannelItemViewModel> DisplayableItems()
    {
        IEnumerable<ChannelItemViewModel> items = _hideSeparators
            ? _allChannels.Where(item => !ChannelSeparators.IsSeparator(item.Title))
            : _allChannels;
        return _hideAdultContent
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

    private static void AddSections(ObservableCollection<ContentSection> sections, List<ChannelItemViewModel> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        sections.Add(new ContentSection("Top 10", items.Take(10).ToList()));
        sections.Add(new ContentSection("Recientes", items.AsEnumerable().Reverse().Take(10).ToList()));
        foreach (string? group in items.Select(item => item.Group).Where(group => !string.IsNullOrWhiteSpace(group)).Distinct().Take(3))
        {
            sections.Add(new ContentSection(group!, items.Where(item => item.Group == group).ToList()));
        }
    }

    // La EPG nunca rompe la carga de la lista: si no hay EPG, cada canal
    // explica en su texto que no hay EPG y dónde configurarla.
    private async Task EnrichEpgAsync(string playlistId, CancellationToken cancellationToken)
    {
        try
        {
            _epgGuide = await _epgService.GetCachedGuideAsync(cancellationToken);
            if (_epgGuide is null && !string.IsNullOrWhiteSpace(_lastEpgUrl))
            {
                Result<EpgGuide> loaded = await _epgService.LoadFromUrlAsync(_lastEpgUrl, cancellationToken);
                if (loaded is { IsSuccess: true, Value: not null })
                {
                    _epgGuide = loaded.Value;
                }
            }

            if (_epgGuide is not null)
            {
                await RefreshEpgIfExpiredAsync(cancellationToken);
                await LoadOrBuildMatchesAsync(playlistId, cancellationToken);
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            foreach (ChannelItemViewModel item in _allChannels)
            {
                ApplyEpgToItem(item, now);
            }

            if (_epgGuide is null)
            {
                _logService.LogInfo("EPG", "Sin guía EPG para la lista.");
            }
            else
            {
                int withProgramme = _allChannels.Count(item => item.HasEpgProgramme);
                _logService.LogInfo("EPG", $"EPG aplicada: {withProgramme} de {_allChannels.Count} canales con programa en emisión.");
            }

            await WriteEpgDiagnosticsAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogEpgFailed(ex);
            _logService.LogWarning("EPG", "No se pudo aplicar la EPG a la lista.", ex);
            foreach (ChannelItemViewModel item in _allChannels)
            {
                item.EpgStatusText = "Sin EPG — configúrala en Ajustes.";
                item.ShowEpgStatus = true;
            }
        }
    }

    // Registro de diagnóstico del matching EPG: se reescribe en cada
    // enriquecimiento de la lista. Nunca rompe la carga: si escribir el
    // fichero falla, solo queda registrado en los logs.
    private async Task WriteEpgDiagnosticsAsync(CancellationToken cancellationToken)
    {
        try
        {
            string report = BuildEpgDiagnosticsReport();
            await _epgDiagnosticsStore.SaveAsync(report, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogEpgDiagnosticsFailed(ex);
        }
    }

    // "Con match" cuenta los canales que casan con un canal EPG (tengan o
    // no programa en emisión ahora mismo); "sin match", los que no casan
    // con ninguno. Solo se guarda el host de la URL de la EPG, nunca la
    // query ni el userinfo.
    private string BuildEpgDiagnosticsReport()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        string epgHost = Uri.TryCreate(_lastEpgUrl, UriKind.Absolute, out Uri? epgUri) ? epgUri.Host : "-";
        int epgChannelCount = _epgGuide?.ProgrammesByChannel.Count ?? 0;
        string loadedAt = _epgGuide is null
            ? "sin cargar"
            : _epgGuide.LoadedAt.ToString("yyyy-MM-dd HH:mm:ss UTC", CultureInfo.InvariantCulture);
        var matched = new List<(Channel Channel, string EpgChannelId)>();
        var unmatched = new List<Channel>();
        var conflicts = new List<(Channel Channel, string TvgIdChannelId, string TitleChannelId)>();
        foreach (Channel channel in _allChannels.Select(item => item.Channel))
        {
            string? epgChannelId = _epgGuide is null ? null : FindEpgChannelId(_epgGuide, channel);
            if (epgChannelId is null)
            {
                unmatched.Add(channel);
            }
            else
            {
                matched.Add((channel, epgChannelId));
            }

            if (_epgGuide is not null
                && FindTvgIdConflict(_epgGuide, channel) is { } conflict)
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
        report.Append("Canales de la lista: ").AppendLine(_allChannels.Count.ToString(CultureInfo.InvariantCulture));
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
    // se descarga de nuevo al cargar la lista. Si el refresco falla, se
    // sigue con la guía guardada.
    private async Task RefreshEpgIfExpiredAsync(CancellationToken cancellationToken)
    {
        if (_epgGuide is null)
        {
            return;
        }

        int intervalHours = await _appSettingsStore.GetEpgRefreshIntervalHoursAsync(cancellationToken);
        if (intervalHours <= 0)
        {
            intervalHours = IAppSettingsStore.DefaultEpgRefreshIntervalHours;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (_epgGuide.LoadedAt.AddHours(intervalHours) > now)
        {
            return;
        }

        Result<EpgGuide> refreshed = await _epgService.RefreshAsync(cancellationToken);
        if (refreshed is { IsSuccess: true, Value: not null })
        {
            _epgGuide = refreshed.Value;
        }
        else
        {
            LogEpgRefreshFailed(refreshed.DomainError?.Message ?? "The EPG could not be refreshed.");
        }
    }

    // Matching persistido: si hay un matching guardado para esta lista y
    // esta guía, se usa tal cual; si cambia la lista o la EPG, se
    // regenera con el matching directo + slug y se guarda en local.
    private async Task LoadOrBuildMatchesAsync(string playlistId, CancellationToken cancellationToken)
    {
        if (_epgGuide is null)
        {
            return;
        }

        EpgMatchSet? saved = await _epgMatchStore.GetAsync(cancellationToken);
        if (saved is not null && saved.PlaylistId == playlistId && saved.EpgLoadedAt == _epgGuide.LoadedAt)
        {
            _epgMatches = saved.Matches.ToDictionary(
                match => match.StreamUrl,
                match => match.EpgChannelId,
                StringComparer.Ordinal);
            _epgMatchesLoadedAt = _epgGuide.LoadedAt;
            return;
        }

        var matches = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Channel channel in _allChannels.Select(item => item.Channel))
        {
            string? epgChannelId = FindEpgChannelId(_epgGuide, channel);
            if (epgChannelId is not null)
            {
                matches[channel.StreamUrl.AbsoluteUri] = epgChannelId;
            }
        }

        _epgMatches = matches;
        _epgMatchesLoadedAt = _epgGuide.LoadedAt;
        await _epgMatchStore.SaveAsync(
            new EpgMatchSet(
                playlistId,
                _epgGuide.LoadedAt,
                matches.Select(pair => new EpgChannelMatch(pair.Key, pair.Value)).ToList()),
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
            && _epgMatches.TryGetValue(channel.StreamUrl.AbsoluteUri, out string? epgChannelId)
            && guide.HasChannel(epgChannelId))
        {
            return guide.GetProgrammes(epgChannelId);
        }

        return FindProgrammes(guide, channel);
    }

    private void ApplyEpgToItem(ChannelItemViewModel item, DateTimeOffset now)
    {
        if (_epgGuide is null)
        {
            item.CurrentProgrammeTitle = null;
            item.EpgProgress = 0;
            item.HasEpgProgramme = false;
            item.EpgIconUrl = null;
            item.EpgStatusText = "Sin EPG — configúrala en Ajustes.";
            item.ShowEpgStatus = true;
            return;
        }

        EpgProgramme? programme = FindCurrentProgramme(item);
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

    private EpgProgramme? FindCurrentProgramme(ChannelItemViewModel item)
    {
        if (_epgGuide is null)
        {
            return null;
        }

        IReadOnlyList<EpgProgramme> programmes = FindProgrammesFor(_epgGuide, item.Channel);
        return programmes.FirstOrDefault(programme => programme.IsLiveAt(_timeProvider.GetUtcNow()));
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
    private void SetFavouriteKind(ContentKind kind) => FavouriteKind = kind;

    [RelayCommand]
    private async Task SelectGroupNameAsync(string groupName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SelectedGroupName = groupName;
        await Task.CompletedTask;
    }

    // Aplica el filtro a la lista cacheada en memoria, sin volver a
    // descargar ni parsear nada. Si la firma del filtro no ha cambiado
    // desde la última aplicación, no reconstruye VisibleChannels.
    [RelayCommand]
    private void ApplyFilter() => RebuildVisibleChannels(FilterApplyMode.SkipIfUnchanged);

    private void ApplyFilterForced() => RebuildVisibleChannels(FilterApplyMode.Force);

    private void RebuildVisibleChannels(FilterApplyMode mode)
    {
        if (_suppressFilterApply)
        {
            return;
        }

        FilterSignature signature = BuildFilterSignature();
        if (mode == FilterApplyMode.SkipIfUnchanged && signature == _lastAppliedSignature)
        {
            return;
        }

        // IsBusy se mantiene activo mientras se reconstruye la lista
        // visible, para que se vean los spinners; si ya estaba activo
        // (carga de la lista en curso), se deja como estaba.
        bool wasBusy = IsBusy;
        IsBusy = true;
        try
        {
            _filteredItems = BuildFilteredItems();
            _lastAppliedSignature = signature;
            _visibleItemCount = Math.Min(VisiblePageSize, _filteredItems.Count);
            VisibleChannels.Clear();
            foreach (ChannelItemViewModel item in _filteredItems.Take(_visibleItemCount))
            {
                VisibleChannels.Add(item);
            }
        }
        finally
        {
            if (!wasBusy)
            {
                IsBusy = false;
            }
        }
    }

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
    private List<ChannelItemViewModel> BuildFilteredItems()
    {
        IEnumerable<ChannelItemViewModel> query = _allChannels;

        if (FilterKind is not null)
        {
            query = query.Where(item => item.Channel.Kind == FilterKind.Value);
        }

        if (ShowFavouritesOnly)
        {
            query = query.Where(item => item.IsFavourite);
            if (FavouriteKind is not null)
            {
                query = query.Where(item => item.Channel.Kind == FavouriteKind.Value);
            }
        }

        if (!string.IsNullOrWhiteSpace(SelectedGroup))
        {
            query = query.Where(item => item.Group == SelectedGroup);
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            query = query.Where(item => item.Title.Contains(SearchText, StringComparison.OrdinalIgnoreCase));
        }

        if (_hideSeparators)
        {
            query = query.Where(item => !ChannelSeparators.IsSeparator(item.Title));
        }

        if (_hideAdultContent)
        {
            query = query.Where(item => !AdultContentFilter.IsAdultGroup(item.Group));
        }

        var filtered = query.ToList();
        return _groupChannels ? GroupItems(filtered) : UngroupItems(filtered);
    }

    // Un elemento por grupo de canales repetidos: el representante es la
    // primera variante y guarda todas las variantes para el popup.
    private static List<ChannelItemViewModel> GroupItems(List<ChannelItemViewModel> items)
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
        foreach (string key in order)
        {
            List<ChannelItemViewModel> group = groups[key];
            ChannelItemViewModel representative = group[0];
            representative.Variants = group.Count > 1 ? group : null;
            for (int i = 1; i < group.Count; i++)
            {
                group[i].Variants = null;
            }

            representatives.Add(representative);
        }

        return representatives;
    }

    // Sin agrupación, todos los canales sueltos y sin variantes
    // pendientes de una agrupación anterior.
    private static List<ChannelItemViewModel> UngroupItems(List<ChannelItemViewModel> items)
    {
        foreach (ChannelItemViewModel item in items)
        {
            item.Variants = null;
        }

        return items;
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

            ApplyFilterForced();
        }
        else
        {
            ApplyFilter();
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
                ApplyFilterForced();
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

    partial void OnSearchTextChanged(string value) => ApplyFilter();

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

        ApplyFilter();
    }

    partial void OnSelectedGroupNameChanged(string value)
    {
        string? group = string.IsNullOrWhiteSpace(value) || value == AllGroupsLabel ? null : value;
        if (group != SelectedGroup)
        {
            SelectedGroup = group;
        }
    }

    partial void OnShowFavouritesOnlyChanged(bool value) => ApplyFilter();

    partial void OnFilterKindChanged(ContentKind? value) => ApplyFilter();

    partial void OnFavouriteKindChanged(ContentKind? value) => ApplyFilter();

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
