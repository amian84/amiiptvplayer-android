using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class ProfileViewModel : ObservableObject
{
    private readonly PlaylistService _playlistService;
    private readonly IPlaylistStore _playlistStore;
    private readonly IFavouriteStore _favouriteStore;
    private readonly IHistoryStore _historyStore;
    private readonly IProfileStore _profileStore;

    public ProfileViewModel(
        PlaylistService playlistService,
        IPlaylistStore playlistStore,
        IFavouriteStore favouriteStore,
        IHistoryStore historyStore,
        IProfileStore profileStore)
    {
        ArgumentNullException.ThrowIfNull(playlistService);
        ArgumentNullException.ThrowIfNull(playlistStore);
        ArgumentNullException.ThrowIfNull(favouriteStore);
        ArgumentNullException.ThrowIfNull(historyStore);
        ArgumentNullException.ThrowIfNull(profileStore);
        _playlistService = playlistService;
        _playlistStore = playlistStore;
        _favouriteStore = favouriteStore;
        _historyStore = historyStore;
        _profileStore = profileStore;
    }

    [ObservableProperty]
    private string _displayName = string.Empty;

    [ObservableProperty]
    private string _initials = "?";

    [ObservableProperty]
    private int _channelCount;

    [ObservableProperty]
    private int _favouriteCount;

    [ObservableProperty]
    private int _historyCount;

    [ObservableProperty]
    private int _savedPlaylistCount;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private string _appVersion = AppInfo.VersionString;

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        DisplayName = await _profileStore.GetDisplayNameAsync(cancellationToken);
        IReadOnlyList<SavedPlaylist> saved = await _playlistStore.GetAllAsync(cancellationToken);
        SavedPlaylistCount = saved.Count;
        SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);
        if (active is not null)
        {
            Result<Playlist> result = await _playlistService.LoadSavedAsync(active, cancellationToken);
            ChannelCount = result is { IsSuccess: true, Value: not null } ? result.Value.Channels.Count : 0;
        }
        else
        {
            ChannelCount = 0;
        }

        FavouriteCount = (await _favouriteStore.GetAllAsync(cancellationToken)).Count;
        HistoryCount = (await _historyStore.GetRecentAsync(cancellationToken)).Count;
    }

    [RelayCommand]
    private async Task SaveDisplayNameAsync(CancellationToken cancellationToken)
    {
        await _profileStore.SaveDisplayNameAsync(DisplayName, cancellationToken);
        StatusMessage = "Nombre guardado.";
    }

    [RelayCommand]
    private async Task ClearHistoryAsync(CancellationToken cancellationToken)
    {
        await _historyStore.ClearAsync(cancellationToken);
        HistoryCount = 0;
        StatusMessage = "Historial borrado.";
    }

    // The generated RelayCommand is bound from XAML as an instance property,
    // so these navigation methods must stay instance methods (CA1822).
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "RelayCommand is bound from XAML as an instance property.")]
    [RelayCommand]
    private async Task GoToFavouritesAsync(CancellationToken cancellationToken) =>
        await Shell.Current.GoToAsync("//FavouritesPage");

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "RelayCommand is bound from XAML as an instance property.")]
    [RelayCommand]
    private async Task GoToPlaylistsAsync(CancellationToken cancellationToken) =>
        await Shell.Current.GoToAsync(nameof(Views.AddPlaylistPage));

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "RelayCommand is bound from XAML as an instance property.")]
    [RelayCommand]
    private async Task GoToThemesAsync(CancellationToken cancellationToken) =>
        await Shell.Current.GoToAsync(nameof(Views.ThemesPage));

    [RelayCommand]
    private Task ShowXtreamInfoAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StatusMessage = "La cuenta Xtream llegará en una próxima versión.";
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ShowDownloadsInfoAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StatusMessage = "Las descargas llegarán en una próxima versión.";
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ShowAboutAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StatusMessage = $"Ami IPTV {AppVersion} para Android, con AmiIptvParser.";
        return Task.CompletedTask;
    }

    partial void OnDisplayNameChanged(string value) => Initials = ComputeInitials(value);

    private static string ComputeInitials(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "?";
        }

        string[] parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => string.Concat(parts[0][..1], parts[1][..1]).ToUpperInvariant(),
        };
    }
}
