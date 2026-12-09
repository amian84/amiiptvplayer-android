using System.Collections.ObjectModel;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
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
    private readonly List<ChannelItemViewModel> _allChannels = [];
    private bool _initialized;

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
    }

    public const string AllGroupsLabel = "Todos";

    public ObservableCollection<ChannelItemViewModel> VisibleChannels { get; } = [];

    public ObservableCollection<string> GroupNames { get; } = [];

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

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _hasNoPlaylist;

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

    public void ResetFilter()
    {
        FilterKind = null;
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
            IReadOnlyList<Uri> favourites = await _favouriteStore.GetAllAsync(cancellationToken);
            _allChannels.Clear();
            foreach (Channel channel in playlist.Channels)
            {
                var item = new ChannelItemViewModel(channel, ToggleFavouriteCommand)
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

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the active playlist.")]
    private partial void LogLoadFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to play the selected channel.")]
    private partial void LogPlayChannelFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to toggle the favourite flag.")]
    private partial void LogToggleFavouriteFailed(Exception exception);

    [LoggerMessage(EventId = 4, Level = LogLevel.Error, Message = "Failed to navigate to the add playlist page.")]
    private partial void LogNavigateToAddPlaylistFailed(Exception exception);
}
