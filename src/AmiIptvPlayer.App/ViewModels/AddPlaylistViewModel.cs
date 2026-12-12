using System.Collections.ObjectModel;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class AddPlaylistViewModel : ObservableObject
{
    private readonly PlaylistService _playlistService;
    private readonly IPlaylistStore _playlistStore;
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly ILogger<AddPlaylistViewModel> _logger;
    private readonly ILogService _logService;

    public AddPlaylistViewModel(
        PlaylistService playlistService,
        IPlaylistStore playlistStore,
        ChannelsViewModel channelsViewModel,
        ILogger<AddPlaylistViewModel> logger,
        ILogService? logService = null)
    {
        ArgumentNullException.ThrowIfNull(playlistService);
        ArgumentNullException.ThrowIfNull(playlistStore);
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        _playlistService = playlistService;
        _playlistStore = playlistStore;
        _channelsViewModel = channelsViewModel;
        _logger = logger;
        _logService = logService ?? NullLogService.Instance;
        UserAgent = PlaylistOptions.Default.DefaultUserAgent;
        TimeoutSeconds = PlaylistOptions.Default.DefaultTimeoutSeconds;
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
    private bool _isBusy;

    [ObservableProperty]
    private string? _statusMessage;

    // Edición de una lista existente (pauta 65): el formulario es el
    // mismo que el de añadir; EditingPlaylistId guarda qué lista se
    // está editando (null = añadiendo una nueva) y el título y el
    // botón cambian según el modo.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    [NotifyPropertyChangedFor(nameof(FormTitle))]
    [NotifyPropertyChangedFor(nameof(SaveButtonText))]
    private string? _editingPlaylistId;

    public bool IsEditing => EditingPlaylistId is not null;

    public string FormTitle => IsEditing ? "Editar lista" : "Añadir lista";

    public string SaveButtonText => IsEditing ? "Guardar cambios" : "Cargar lista";

    [RelayCommand]
    private async Task LoadSavedPlaylistsAsync(CancellationToken cancellationToken)
    {
        // Cargar las listas deja la UI no responsiva si hay muchas:
        // el spinner se activa y se cede una vez para que se pinte.
        IsBusy = true;
        try
        {
            await Task.Yield();
            await LoadSavedPlaylistsCoreAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudieron cargar las listas guardadas.";
            LogLoadSavedPlaylistsFailed(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Carga sin tocar IsBusy: la usan SaveAndLoadAsync, SetActiveAsync y
    // DeleteAsync, que ya gestionan el spinner del trabajo completo.
    private async Task LoadSavedPlaylistsCoreAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<SavedPlaylist> saved = await _playlistStore.GetAllAsync(cancellationToken);
        SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);
        SavedPlaylists.Clear();
        foreach (SavedPlaylist playlist in saved)
        {
            SavedPlaylists.Add(new SavedPlaylistItemViewModel(playlist, SetActiveCommand, EditCommand, DeleteCommand, playlist.Id == active?.Id));
        }
    }

    // Editar una lista guardada (pauta 65): rellena el formulario con
    // sus datos; guardar conserva su Id (y si es la activa, sigue
    // siéndolo y se recarga su contenido).
    [RelayCommand]
    private void Edit(SavedPlaylist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        EditingPlaylistId = playlist.Id;
        PlaylistUrl = playlist.Url.ToString();
        PlaylistName = playlist.Name;
        UserAgent = playlist.UserAgent;
        TimeoutSeconds = playlist.TimeoutSeconds;
        StatusMessage = $"Editando la lista: {playlist.Name}.";
    }

    [RelayCommand]
    private void CancelEdit()
    {
        ResetForm();
        StatusMessage = null;
    }

    private void ResetForm()
    {
        EditingPlaylistId = null;
        PlaylistUrl = string.Empty;
        PlaylistName = string.Empty;
        UserAgent = PlaylistOptions.Default.DefaultUserAgent;
        TimeoutSeconds = PlaylistOptions.Default.DefaultTimeoutSeconds;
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
            await Task.Yield();
            bool editing = IsEditing;
            var saved = new SavedPlaylist(
                EditingPlaylistId ?? Guid.NewGuid().ToString("N"),
                string.IsNullOrWhiteSpace(PlaylistName) ? uri.Host : PlaylistName,
                uri,
                UserAgent,
                TimeoutSeconds,
                null);

            // Load first: a broken list is never saved nor activated,
            // and a broken edit never overwrites the saved list.
            Result<Playlist> result = await _playlistService.LoadSavedAsync(saved, cancellationToken);
            if (result.IsFailure)
            {
                StatusMessage = result.DomainError?.Message ?? "No se pudo cargar la lista.";
                _logService.LogWarning("Lista", $"No se pudo cargar la lista ({saved.Name}): {StatusMessage}");
                return;
            }

            SavedPlaylist? activeBefore = await _playlistStore.GetActiveAsync(cancellationToken);
            await _playlistStore.SaveAsync(saved, cancellationToken);
            int entries = result.Value?.Channels.Count ?? 0;

            if (!editing)
            {
                await _playlistStore.SetActiveAsync(saved.Id, cancellationToken);
                _logService.LogInfo("Lista", $"Lista guardada y activada: {saved.Name}, {entries} entradas.");
                await LoadSavedPlaylistsCoreAsync(cancellationToken);
                await _channelsViewModel.ReloadAsync(cancellationToken);
                await Shell.Current.GoToAsync("//ChannelsPage");
                return;
            }

            // Edición guardada (pauta 65): si era la lista activa se
            // recarga su contenido (la EPG por defecto derivada cambia
            // con la nueva URL); si no, solo se refresca la lista de
            // guardadas y la activa sigue como estaba.
            _logService.LogInfo("Lista", $"Lista editada: {saved.Name}, {entries} entradas.");
            await LoadSavedPlaylistsCoreAsync(cancellationToken);
            if (activeBefore?.Id == saved.Id)
            {
                await _channelsViewModel.ReloadAsync(cancellationToken);
            }

            ResetForm();
            StatusMessage = $"Lista actualizada: {saved.Name}.";
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudo guardar la lista.";
            LogSaveAndLoadFailed(ex);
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
        // Activar otra lista la recarga (refresco) y la marca como
        // activa: el spinner se activa y se cede una vez para que se
        // pinte antes del trabajo pesado.
        IsBusy = true;
        try
        {
            await Task.Yield();
            await _playlistStore.SetActiveAsync(playlist.Id, cancellationToken);
            await LoadSavedPlaylistsCoreAsync(cancellationToken);
            await _channelsViewModel.ReloadAsync(cancellationToken);
            StatusMessage = $"Lista activa: {playlist.Name}.";
            _logService.LogInfo("Lista", $"Lista activada: {playlist.Name}.");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudo activar la lista.";
            LogSetActiveFailed(ex);
            _logService.LogError("Lista", $"No se pudo activar la lista: {playlist.Name}.", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(SavedPlaylist playlist, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        try
        {
            await _playlistStore.DeleteAsync(playlist.Id, cancellationToken);
            await LoadSavedPlaylistsCoreAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudo borrar la lista.";
            LogDeleteFailed(ex);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the saved playlists.")]
    private partial void LogLoadSavedPlaylistsFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to save and load the playlist.")]
    private partial void LogSaveAndLoadFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to set the active playlist.")]
    private partial void LogSetActiveFailed(Exception exception);

    [LoggerMessage(EventId = 4, Level = LogLevel.Error, Message = "Failed to delete the playlist.")]
    private partial void LogDeleteFailed(Exception exception);
}
