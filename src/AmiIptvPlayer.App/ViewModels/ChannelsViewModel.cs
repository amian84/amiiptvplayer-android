using System.Collections.ObjectModel;
using System.Globalization;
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
    private readonly TimeProvider _timeProvider;
    private readonly List<ChannelItemViewModel> _allChannels = [];
    private bool _initialized;
    private string? _lastEpgUrl;
    private EpgGuide? _epgGuide;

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
            await EnrichEpgAsync(cancellationToken);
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
    private async Task EnrichEpgAsync(CancellationToken cancellationToken)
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

            DateTimeOffset now = _timeProvider.GetUtcNow();
            foreach (ChannelItemViewModel item in _allChannels)
            {
                ApplyEpgToItem(item, now);
            }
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

        return FindCurrentProgramme(_epgGuide, item.Channel, _timeProvider.GetUtcNow());
    }

    // Matching canal ↔ EPG, compartido con la Guía: primero por tvg-id,
    // si no, por nombre de canal (exacto o por prefijo).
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
        string? tvgId = NormalizeKey(channel.TvgId);
        if (!string.IsNullOrWhiteSpace(tvgId) && guide.HasChannel(tvgId))
        {
            return guide.GetProgrammes(tvgId);
        }

        string? title = NormalizeKey(channel.Title);
        if (string.IsNullOrWhiteSpace(title))
        {
            return [];
        }

        foreach (string key in guide.ProgrammesByChannel.Keys)
        {
            if (key == title || (key.Length >= 3 && title.StartsWith(key, StringComparison.Ordinal)) || (title.Length >= 3 && key.StartsWith(title, StringComparison.Ordinal)))
            {
                return guide.GetProgrammes(key);
            }
        }

        // Slug fallback: las EPG (iptv-epg.org, open-epg.com) usan ids como
        // "AMCLiving.es" o "Antena3.es", mientras la lista trae títulos como
        // "ES - AMC Living" o "ES - Antena 3". Quitando el prefijo de país,
        // el sufijo ".es", las tildes y todo lo que no sea letra o dígito,
        // ambos quedan en "amcliving" / "antena3" y casan.
        string? titleSlug = SlugKey(channel.Title);
        string? tvgIdSlug = SlugKey(channel.TvgId);
        if (string.IsNullOrWhiteSpace(titleSlug) && string.IsNullOrWhiteSpace(tvgIdSlug))
        {
            return [];
        }

        foreach (string key in guide.ProgrammesByChannel.Keys)
        {
            string keySlug = SlugKey(key);
            if (!string.IsNullOrWhiteSpace(keySlug) && (keySlug == titleSlug || keySlug == tvgIdSlug))
            {
                return guide.GetProgrammes(key);
            }
        }

        return [];
    }

    private static string? NormalizeKey(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    // "ES - AMC Living" -> "amcliving"; "Antena3.es" -> "antena3";
    // "7 Región de Murcia.es" -> "7regiondemurcia".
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

        string text = letters.ToString();
        foreach (string prefix in new[] { "es - ", "es: ", "es " })
        {
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                text = text[prefix.Length..];
                break;
            }
        }

        if (text.EndsWith(".es", StringComparison.Ordinal))
        {
            text = text[..^3];
        }

        var slug = new StringBuilder(text.Length);
        foreach (char character in text)
        {
            if ((character >= 'a' && character <= 'z') || (character >= '0' && character <= '9'))
            {
                slug.Append(character);
            }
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
            await _playerViewModel.PlayChannelAsync(channel, VisibleChannels, cancellationToken);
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
}
