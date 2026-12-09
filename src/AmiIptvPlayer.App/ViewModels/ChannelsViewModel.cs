using System.Collections.ObjectModel;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class ChannelsViewModel : ObservableObject
{
    private readonly PlaylistService _playlistService;
    private readonly IPlaylistStore _playlistStore;
    private readonly IFavouriteStore _favouriteStore;
    private readonly IHistoryStore _historyStore;
    private readonly PlayerViewModel _playerViewModel;
    private readonly List<ChannelItemViewModel> _allChannels = [];
    private bool _initialized;

    public ChannelsViewModel(
        PlaylistService playlistService,
        IPlaylistStore playlistStore,
        IFavouriteStore favouriteStore,
        IHistoryStore historyStore,
        PlayerViewModel playerViewModel)
    {
        ArgumentNullException.ThrowIfNull(playlistService);
        ArgumentNullException.ThrowIfNull(playlistStore);
        ArgumentNullException.ThrowIfNull(favouriteStore);
        ArgumentNullException.ThrowIfNull(historyStore);
        ArgumentNullException.ThrowIfNull(playerViewModel);
        _playlistService = playlistService;
        _playlistStore = playlistStore;
        _favouriteStore = favouriteStore;
        _historyStore = historyStore;
        _playerViewModel = playerViewModel;
    }

    public ObservableCollection<ChannelItemViewModel> VisibleChannels { get; } = [];

    public ObservableCollection<GroupItemViewModel> Groups { get; } = [];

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

    public void ResetFilter()
    {
        FilterKind = null;
        ShowFavouritesOnly = false;
        SelectedGroup = null;
        SearchText = string.Empty;
        ApplyFilter();
    }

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

            Groups.Clear();
            foreach (string group in playlist.Groups)
            {
                Groups.Add(new GroupItemViewModel(group, SelectGroupCommand));
            }

            ApplyFilter();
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

    [RelayCommand]
    private void SelectGroup(string? group)
    {
        SelectedGroup = group;
        ApplyFilter();
    }

    private async Task SelectChannelAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        await _playerViewModel.PlayChannelAsync(channel, VisibleChannels, cancellationToken);
        await _historyStore.AddAsync(channel.Channel.StreamUrl, cancellationToken);
        await Shell.Current.GoToAsync(nameof(Views.PlayerPage));
    }

    [RelayCommand]
    private async Task ToggleFavouriteAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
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

    [RelayCommand]
    private async Task GoToAddPlaylistAsync(CancellationToken cancellationToken) =>
        await Shell.Current.GoToAsync(nameof(Views.AddPlaylistPage));

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedChannelChanged(ChannelItemViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        SelectedChannel = null;
        _ = SelectChannelAsync(value, CancellationToken.None);
    }

    partial void OnSelectedGroupChanged(string? value) => ApplyFilter();

    partial void OnShowFavouritesOnlyChanged(bool value) => ApplyFilter();

    partial void OnFilterKindChanged(ContentKind? value) => ApplyFilter();
}
