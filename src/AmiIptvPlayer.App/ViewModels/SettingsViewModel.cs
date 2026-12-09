using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly PlaylistService _playlistService;
    private readonly IPlaylistStore _playlistStore;
    private readonly IFavouriteStore _favouriteStore;
    private readonly IHistoryStore _historyStore;
    private readonly IAppSettingsStore _appSettingsStore;
    private readonly ILogger<SettingsViewModel> _logger;
    private bool _loadingSettings;

    public SettingsViewModel(SettingsViewModelDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        _playlistService = dependencies.PlaylistService;
        _playlistStore = dependencies.PlaylistStore;
        _favouriteStore = dependencies.FavouriteStore;
        _historyStore = dependencies.HistoryStore;
        _appSettingsStore = dependencies.AppSettingsStore;
        _logger = dependencies.Logger;
        _appVersion = dependencies.AppVersion;
    }

    [ObservableProperty]
    private int _channelCount;

    [ObservableProperty]
    private int _favouriteCount;

    [ObservableProperty]
    private int _historyCount;

    [ObservableProperty]
    private int _savedPlaylistCount;

    [ObservableProperty]
    private bool _resetFiltersOnTabChange = true;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private string _appVersion = string.Empty;

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            bool resetFilters = await _appSettingsStore.GetResetFiltersOnTabChangeAsync(cancellationToken);
            _loadingSettings = true;
            try
            {
                ResetFiltersOnTabChange = resetFilters;
            }
            finally
            {
                _loadingSettings = false;
            }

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
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "The settings could not be loaded.";
            LogLoadFailed(ex);
        }
    }

    [RelayCommand]
    private async Task ClearHistoryAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _historyStore.ClearAsync(cancellationToken);
            HistoryCount = 0;
            StatusMessage = "Historial borrado.";
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "The history could not be cleared.";
            LogClearHistoryFailed(ex);
        }
    }

    // The generated RelayCommand is bound from XAML as an instance property,
    // so these navigation methods must stay instance methods (CA1822).
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "RelayCommand is bound from XAML as an instance property.")]
    [RelayCommand]
    private async Task GoToFavouritesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Shell.Current.GoToAsync("//FavouritesPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "The favourites page could not be opened.";
            LogNavigateToFavouritesFailed(ex);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "RelayCommand is bound from XAML as an instance property.")]
    [RelayCommand]
    private async Task GoToPlaylistsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Shell.Current.GoToAsync("AddPlaylistPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "The playlists page could not be opened.";
            LogNavigateToAddPlaylistFailed(ex);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "RelayCommand is bound from XAML as an instance property.")]
    [RelayCommand]
    private async Task GoToThemesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Shell.Current.GoToAsync("ThemesPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "The themes page could not be opened.";
            LogNavigateToThemesFailed(ex);
        }
    }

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

    partial void OnResetFiltersOnTabChangeChanged(bool value)
    {
        if (_loadingSettings)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SaveResetFiltersOnTabChangeAsync(value, CancellationToken.None),
            _logger,
            _ => StatusMessage = "The setting could not be saved.");
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the settings.")]
    private partial void LogLoadFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to clear the history.")]
    private partial void LogClearHistoryFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to navigate to the favourites page.")]
    private partial void LogNavigateToFavouritesFailed(Exception exception);

    [LoggerMessage(EventId = 4, Level = LogLevel.Error, Message = "Failed to navigate to the add playlist page.")]
    private partial void LogNavigateToAddPlaylistFailed(Exception exception);

    [LoggerMessage(EventId = 5, Level = LogLevel.Error, Message = "Failed to navigate to the themes page.")]
    private partial void LogNavigateToThemesFailed(Exception exception);
}
