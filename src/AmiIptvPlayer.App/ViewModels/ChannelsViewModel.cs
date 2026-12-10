using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Maui.Views;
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
        _timeProvider = dependencies.TimeProvider;
    }

    public const string AllGroupsLabel = "Todos";

    public IReadOnlyList<ChannelItemViewModel> AllChannels => _allChannels;

    public ObservableCollection<ChannelItemViewModel> VisibleChannels { get; } = [];

    public ObservableCollection<string> GroupNames { get; } = [];

    // Inicio: canales en directo, películas y series para los carruseles.
    public ObservableCollection<ChannelItemViewModel> NowPlayingItems { get; } = [];

    public ObservableCollection<ChannelItemViewModel> TopMovies { get; } = [];

    public ObservableCollection<ChannelItemViewModel> TopSeries { get; } = [];

    public ObservableCollection<ContentSection> MovieSections { get; } = [];

    public ObservableCollection<ContentSection> SeriesSections { get; } = [];

    public bool HasNoMovieSections => MovieSections.Count == 0;

    public bool HasNoSeriesSections => SeriesSections.Count == 0;

    [ObservableProperty]
    private string _selectedGroupName = AllGroupsLabel;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private ChannelItemViewModel? _selectedChannel;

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
    private MediaSource? _inlineSource;

    [ObservableProperty]
    private string? _inlineNowPlaying;

    [ObservableProperty]
    private ChannelItemViewModel? _inlineChannel;

    public bool HasInlineChannel => InlineChannel is not null;

    public bool HasNoInlineChannel => InlineChannel is null;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        await LoadAsync(cancellationToken);
    }

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        _initialized = false;
        ResetFilter();
        await InitializeAsync(cancellationToken);
    }

    public async Task EnterHomeTabAsync(CancellationToken cancellationToken = default)
    {
        if (await ShouldResetFiltersAsync(cancellationToken))
        {
            ResetFilter();
        }

        FilterKind = null;
        ShowFavouritesOnly = false;
        await InitializeAsync(cancellationToken);
    }

    public async Task EnterChannelsTabAsync(CancellationToken cancellationToken = default)
    {
        if (await ShouldResetFiltersAsync(cancellationToken))
        {
            ResetFilter();
        }

        await InitializeAsync(cancellationToken);
    }

    public async Task EnterFavouritesTabAsync(CancellationToken cancellationToken = default)
    {
        if (await ShouldResetFiltersAsync(cancellationToken))
        {
            ResetFilter();
        }

        FilterKind = null;
        ShowFavouritesOnly = true;
        FavouriteKind = ContentKind.Live;
        await InitializeAsync(cancellationToken);
    }

    public async Task EnterMoviesTabAsync(CancellationToken cancellationToken = default)
    {
        if (await ShouldResetFiltersAsync(cancellationToken))
        {
            ResetFilter();
        }

        ShowFavouritesOnly = false;
        FilterKind = ContentKind.Movie;
        await InitializeAsync(cancellationToken);
    }

    public async Task EnterSeriesTabAsync(CancellationToken cancellationToken = default)
    {
        if (await ShouldResetFiltersAsync(cancellationToken))
        {
            ResetFilter();
        }

        ShowFavouritesOnly = false;
        FilterKind = ContentKind.Episode;
        await InitializeAsync(cancellationToken);
    }

    public void ResetFilter()
    {
        FilterKind = null;
        FavouriteKind = null;
        ShowFavouritesOnly = false;
        SelectedGroupName = AllGroupsLabel;
        SearchText = string.Empty;
        ApplyFilter();
    }

    private Task<bool> ShouldResetFiltersAsync(CancellationToken cancellationToken) =>
        _appSettingsStore.GetResetFiltersOnTabChangeAsync(cancellationToken);

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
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
                return;
            }

            Result<Playlist> result = await _playlistService.LoadSavedAsync(active, cancellationToken);
            if (result.IsFailure || result.Value is null)
            {
                ErrorMessage = result.DomainError?.Message ?? "The playlist could not be loaded.";
                return;
            }

            Playlist playlist = result.Value;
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

            GroupNames.Clear();
            GroupNames.Add(AllGroupsLabel);
            foreach (string group in playlist.Groups)
            {
                GroupNames.Add(group);
            }

            // A newly loaded playlist always starts on "Todos", even when the
            // previously selected group is no longer in the list.
            SelectedGroupName = AllGroupsLabel;
            SelectedGroup = null;

            ApplyFilter();
            BuildHomeCarousels();
            BuildSections();
            await EnrichEpgAsync(active.Id, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The playlist could not be loaded.";
            LogLoadFailed(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void BuildHomeCarousels()
    {
        NowPlayingItems.Clear();
        foreach (ChannelItemViewModel item in _allChannels.Where(item => item.Channel.Kind is ContentKind.Live).Take(20))
        {
            NowPlayingItems.Add(item);
        }

        TopMovies.Clear();
        foreach (ChannelItemViewModel item in _allChannels.Where(item => item.Channel.Kind is ContentKind.Movie).Take(10))
        {
            TopMovies.Add(item);
        }

        TopSeries.Clear();
        foreach (ChannelItemViewModel item in _allChannels.Where(item => item.Channel.Kind is ContentKind.Episode).Take(10))
        {
            TopSeries.Add(item);
        }
    }

    private void BuildSections()
    {
        MovieSections.Clear();
        AddSections(MovieSections, _allChannels.Where(item => item.Channel.Kind is ContentKind.Movie).ToList());
        SeriesSections.Clear();
        AddSections(SeriesSections, _allChannels.Where(item => item.Channel.Kind is ContentKind.Episode).ToList());
        OnPropertyChanged(nameof(HasNoMovieSections));
        OnPropertyChanged(nameof(HasNoSeriesSections));
    }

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

            await WriteEpgDiagnosticsAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogEpgFailed(ex);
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
            (string title, string message) = BuildChannelInfo(item);
            bool play = await Shell.Current.DisplayAlertAsync(title, message, "Reproducir", "Cerrar");
            if (play)
            {
                await SelectChannelAsync(item, cancellationToken);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The channel information could not be shown.";
            LogShowInfoFailed(ex);
        }
    }

    [RelayCommand]
    private void PlayInline(ChannelItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        InlineChannel = item;
        InlineSource = MediaSource.FromUri(item.Channel.StreamUrl);
        InlineNowPlaying = item.Title;
        OnPropertyChanged(nameof(HasInlineChannel));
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

    [RelayCommand]
    private void ApplyFilter()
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

        VisibleChannels.Clear();
        foreach (ChannelItemViewModel item in query)
        {
            VisibleChannels.Add(item);
        }
    }

    private async Task SelectChannelAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        try
        {
            await _playerViewModel.PlayChannelAsync(channel, cancellationToken);
            await _historyStore.AddAsync(channel.Channel.StreamUrl, cancellationToken);
            await Shell.Current.GoToAsync("PlayerPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The channel could not be played.";
            LogPlayChannelFailed(ex);
        }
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
                ApplyFilter();
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The favourite could not be updated.";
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
            ErrorMessage = "The channels page could not be opened.";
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
            ErrorMessage = "The movies page could not be opened.";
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
            ErrorMessage = "The series page could not be opened.";
            LogNavigateFailed(ex);
        }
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
            ErrorMessage = "The add playlist page could not be opened.";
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
            _ => ErrorMessage = "The channel could not be played.");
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
