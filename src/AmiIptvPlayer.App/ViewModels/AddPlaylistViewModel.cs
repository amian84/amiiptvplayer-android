using System.Collections.ObjectModel;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class AddPlaylistViewModel : ObservableObject
{
    private readonly PlaylistService _playlistService;
    private readonly IPlaylistStore _playlistStore;
    private readonly ChannelsViewModel _channelsViewModel;

    public AddPlaylistViewModel(
        PlaylistService playlistService,
        IPlaylistStore playlistStore,
        ChannelsViewModel channelsViewModel)
    {
        ArgumentNullException.ThrowIfNull(playlistService);
        ArgumentNullException.ThrowIfNull(playlistStore);
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        _playlistService = playlistService;
        _playlistStore = playlistStore;
        _channelsViewModel = channelsViewModel;
        UserAgent = PlaylistOptions.Default.DefaultUserAgent;
        TimeoutSeconds = PlaylistOptions.Default.DefaultTimeoutSeconds;
        RefreshOnStart = PlaylistOptions.Default.RefreshOnStart;
    }

    public ObservableCollection<SavedPlaylistItemViewModel> SavedPlaylists { get; } = [];

    [ObservableProperty]
    private string _playlistUrl = string.Empty;

    [ObservableProperty]
    private string _playlistName = string.Empty;

    [ObservableProperty]
    private string _userAgent = string.Empty;

    [ObservableProperty]
    private int _timeoutSeconds;

    [ObservableProperty]
    private bool _refreshOnStart;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _statusMessage;

    [RelayCommand]
    private async Task LoadSavedPlaylistsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<SavedPlaylist> saved = await _playlistStore.GetAllAsync(cancellationToken);
        SavedPlaylists.Clear();
        foreach (SavedPlaylist playlist in saved)
        {
            SavedPlaylists.Add(new SavedPlaylistItemViewModel(playlist, SetActiveCommand, DeleteCommand));
        }
    }

    [RelayCommand]
    private async Task SaveAndLoadAsync(CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(PlaylistUrl, UriKind.Absolute, out Uri? uri))
        {
            StatusMessage = "La URL de la lista no es válida.";
            return;
        }

        if (string.IsNullOrWhiteSpace(UserAgent))
        {
            StatusMessage = "El User-Agent no puede estar vacío.";
            return;
        }

        IsBusy = true;
        try
        {
            var saved = new SavedPlaylist(
                Guid.NewGuid().ToString("N"),
                string.IsNullOrWhiteSpace(PlaylistName) ? uri.Host : PlaylistName,
                uri,
                UserAgent,
                TimeoutSeconds,
                RefreshOnStart,
                null);

            await _playlistStore.SaveAsync(saved, cancellationToken);
            await _playlistStore.SetActiveAsync(saved.Id, cancellationToken);

            Result<Playlist> result = await _playlistService.LoadSavedAsync(saved, cancellationToken);
            if (result.IsFailure)
            {
                StatusMessage = result.DomainError?.Message ?? "The playlist could not be loaded.";
                return;
            }

            await LoadSavedPlaylistsAsync(cancellationToken);
            await _channelsViewModel.ReloadAsync(cancellationToken);
            await Shell.Current.GoToAsync("//ChannelsPage");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SetActiveAsync(SavedPlaylist playlist, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        await _playlistStore.SetActiveAsync(playlist.Id, cancellationToken);
        StatusMessage = $"Lista activa: {playlist.Name}.";
    }

    [RelayCommand]
    private async Task DeleteAsync(SavedPlaylist playlist, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        await _playlistStore.DeleteAsync(playlist.Id, cancellationToken);
        await LoadSavedPlaylistsAsync(cancellationToken);
    }
}
