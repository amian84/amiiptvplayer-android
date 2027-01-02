using System.Collections.ObjectModel;
using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Options;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Epg;
using AmiIptvPlayer.Domain.Errors;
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
    private readonly IPlaylistCacheStore _playlistCacheStore;
    private readonly IEpgGuideStore? _epgGuideStore;
    private readonly IEpgMatchStore? _epgMatchStore;

    private readonly INavigationService _navigation;

    public AddPlaylistViewModel(
        PlaylistService playlistService,
        IPlaylistStore playlistStore,
        ChannelsViewModel channelsViewModel,
        ILogger<AddPlaylistViewModel> logger,
        ILogService? logService = null,
        IPlaylistCacheStore? playlistCacheStore = null,
        IEpgGuideStore? epgGuideStore = null,
        IEpgMatchStore? epgMatchStore = null,
        INavigationService? navigation = null)
    {
        ArgumentNullException.ThrowIfNull(playlistService);
        ArgumentNullException.ThrowIfNull(playlistStore);
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        _playlistService = playlistService;
        _navigation = navigation ?? NullNavigationService.Instance;
        ConfirmDeleteAsync = ConfirmDeleteCoreAsync;
        _playlistStore = playlistStore;
        _channelsViewModel = channelsViewModel;
        _logger = logger;
        _logService = logService ?? NullLogService.Instance;
        _playlistCacheStore = playlistCacheStore ?? NullPlaylistCacheStore.Instance;
        _epgGuideStore = epgGuideStore;
        _epgMatchStore = epgMatchStore;
        UserAgent = PlaylistOptions.Default.DefaultUserAgent;
        TimeoutSeconds = PlaylistOptions.Default.DefaultTimeoutSeconds;
    }

    public ObservableCollection<SavedPlaylistItemViewModel> SavedPlaylists { get; } = [];

    // Confirmación antes de borrar (decisión David 2026-12-13):
    // diálogo del Shell; sustituible en tests. Sin Shell (headless)
    // no hay diálogo que mostrar y se sigue.
    public Func<string, string, Task<bool>> ConfirmDeleteAsync { get; set; }

    private Task<bool> ConfirmDeleteCoreAsync(string title, string message) =>
        _navigation.ConfirmAsync(title, message, "Borrar", "Cancelar");

    [ObservableProperty]
    private string _playlistUrl = string.Empty;

    [ObservableProperty]
    private string _playlistName = string.Empty;

    [ObservableProperty]
    private string _userAgent = string.Empty;

    [ObservableProperty]
    private int _timeoutSeconds;

    // Configuración de EPG de la lista (pautas 69 y 72): vive en este
    // formulario, junto al nombre, la URL, el User-Agent y el timeout,
    // porque es de cada lista; en Ajustes generales solo quedan el
    // refresco manual, el estado, la periodicidad global y el
    // diagnóstico. El picker solo alterna la visibilidad del campo de
    // URL: no autoguarda ni refresca nada hasta guardar la lista.
    private const string DefaultEpgSourceLabel = "Por defecto";
    private const string CustomEpgSourceLabel = "Custom";

    public IReadOnlyList<string> EpgSourceModeOptions { get; } = [DefaultEpgSourceLabel, CustomEpgSourceLabel];

    [ObservableProperty]
    private string _selectedEpgSourceMode = DefaultEpgSourceLabel;

    [ObservableProperty]
    private bool _isCustomEpgSource;

    public bool IsDefaultEpgSource => !IsCustomEpgSource;

    // URL custom de la EPG de esta lista (XMLTV). Solo se muestra en
    // modo custom, pero se conserva al pasar a «Por defecto» para
    // cuando se vuelva a custom (pauta 69).
    [ObservableProperty]
    private string _epgUrl = string.Empty;

    // Aviso en el formulario (pauta 72): en modo por defecto, si la
    // URL de la lista escrita no deriva la guía Xtream (sin usuario y
    // contraseña), no habrá EPG hasta pasar a custom. Nunca se muestra
    // la URL derivada, que llevaría credenciales.
    public bool ShowEpgDefaultUnavailableWarning =>
        IsDefaultEpgSource
        && !string.IsNullOrWhiteSpace(PlaylistUrl)
        && (!Uri.TryCreate(PlaylistUrl, UriKind.Absolute, out Uri? playlistUri)
            || EpgSource.DeriveDefaultUrl(playlistUri) is null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    // Con una operación en marcha (guardar, activar, borrar) los
    // botones se deshabilitan y los comandos se ignoran: nada de
    // borrar o editar otra lista en paralelo contra el mismo store.
    public bool IsNotBusy => !IsBusy;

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
        if (IsBusy)
        {
            return;
        }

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

    // Editar una lista guardada (pautas 65 y 72): rellena el
    // formulario con sus datos, incluida su configuración de EPG
    // guardada; guardar conserva su Id (y si es la activa, sigue
    // siéndolo y se recarga su contenido con la fuente nueva).
    [RelayCommand]
    private void Edit(SavedPlaylist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        if (IsBusy)
        {
            return;
        }

        EditingPlaylistId = playlist.Id;
        PlaylistUrl = playlist.Url.ToString();
        PlaylistName = playlist.Name;
        UserAgent = playlist.UserAgent;
        TimeoutSeconds = playlist.TimeoutSeconds;
        SelectedEpgSourceMode = EpgSource.ModeFor(playlist) == EpgSourceMode.Custom
            ? CustomEpgSourceLabel
            : DefaultEpgSourceLabel;
        IsCustomEpgSource = EpgSource.ModeFor(playlist) == EpgSourceMode.Custom;
        EpgUrl = EpgSource.CustomUrlFor(playlist) ?? string.Empty;
        StatusMessage = $"Editando la lista: {playlist.Name}.";
    }

    [RelayCommand]
    private void CancelEdit()
    {
        if (IsBusy)
        {
            return;
        }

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
        SelectedEpgSourceMode = DefaultEpgSourceLabel;
        IsCustomEpgSource = false;
        EpgUrl = string.Empty;
    }

    // El picker de fuente EPG solo alterna la visibilidad del campo
    // de URL (pauta 72): ni guarda la lista ni refresca la guía; eso
    // pasa al guardar el formulario entero.
    partial void OnSelectedEpgSourceModeChanged(string value) =>
        IsCustomEpgSource = value == CustomEpgSourceLabel;

    partial void OnIsCustomEpgSourceChanged(bool value)
    {
        OnPropertyChanged(nameof(IsDefaultEpgSource));
        OnPropertyChanged(nameof(ShowEpgDefaultUnavailableWarning));
    }

    partial void OnPlaylistUrlChanged(string value) =>
        OnPropertyChanged(nameof(ShowEpgDefaultUnavailableWarning));

    private static bool IsValidEpgUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    [RelayCommand]
    private async Task SaveAndLoadAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
        {
            return;
        }

        // Pegar con espacios alrededor es lo normal: se recorta todo
        // antes de validar y guardar, igual que ya se hacía con la
        // URL custom de la EPG.
        PlaylistUrl = PlaylistUrl.Trim();
        PlaylistName = PlaylistName.Trim();
        UserAgent = UserAgent.Trim();
        if (!Uri.TryCreate(PlaylistUrl, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            StatusMessage = "La URL de la lista no es válida.";
            return;
        }

        if (string.IsNullOrWhiteSpace(UserAgent))
        {
            StatusMessage = "El User-Agent no puede estar vacío.";
            return;
        }

        if (TimeoutSeconds is < 5 or > 300)
        {
            StatusMessage = "El timeout debe estar entre 5 y 300 segundos.";
            return;
        }

        // Configuración de EPG del formulario (pauta 72): una lista
        // nueva puede nacer en custom y al editar manda lo que diga el
        // formulario, no la configuración anterior. La URL custom no
        // vacía se valida antes de descargar la lista: si no es
        // http/https no se descarga ni se guarda nada. Vacía se
        // permite (queda sin URL, como al borrarla) y en modo por
        // defecto la URL guardada se conserva aunque esté oculta, sin
        // validar una posible URL legacy.
        EpgSourceMode epgMode = IsCustomEpgSource ? EpgSourceMode.Custom : EpgSourceMode.Default;
        string? epgCustomUrl = string.IsNullOrWhiteSpace(EpgUrl) ? null : EpgUrl.Trim();
        if (epgMode == EpgSourceMode.Custom
            && epgCustomUrl is not null
            && !IsValidEpgUrl(epgCustomUrl))
        {
            StatusMessage = EpgErrors.InvalidUrl.Message;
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
                null,
                epgMode,
                epgCustomUrl);

            // Load first: a broken list is never saved nor activated,
            // and a broken edit never overwrites the saved list.
            Result<PlaylistCatalog> result = await _playlistService.LoadSavedAsync(saved, PlaylistCatalogOptions.Default, cancellationToken);
            if (result.IsFailure)
            {
                StatusMessage = result.DomainError?.Message ?? "No se pudo cargar la lista.";
                _logService.LogWarning("Lista", $"No se pudo cargar la lista ({saved.Name}): {StatusMessage}");
                return;
            }

            SavedPlaylist? activeBefore = await _playlistStore.GetActiveAsync(cancellationToken);
            IReadOnlyList<SavedPlaylist> savedBefore = await _playlistStore.GetAllAsync(cancellationToken);
            SavedPlaylist? previous = savedBefore.FirstOrDefault(other => other.Id == saved.Id);

            // Guardado atómico del formulario entero (pauta 72): la
            // lista solo se guarda tras validar que carga, con la
            // configuración de EPG del formulario ya incluida.
            await _playlistStore.SaveAsync(saved, cancellationToken);
            int entries = result.Value?.EntryCount ?? 0;

            // La lista recién descargada queda como copia local de esa
            // lista (pauta 67): al activarla o recargarla se entra con
            // la copia, sin descargar otra vez lo mismo (antes añadir
            // una lista la descargaba dos veces seguidas).
            if (result.Value is not null)
            {
                await _playlistCacheStore.SaveAsync(saved.Url, result.Value, cancellationToken);
            }

            // Si la edición cambió la URL, la copia de la URL antigua
            // ya no es de ninguna lista guardada y se borra, salvo que
            // otra lista comparta esa URL y su copia (pauta 67).
            if (previous is not null
                && previous.Url != saved.Url
                && !savedBefore.Any(other => other.Id != saved.Id && other.Url == previous.Url))
            {
                await _playlistCacheStore.DeleteAsync(previous.Url, cancellationToken);
            }

            // La lista ya está guardada: el formulario se limpia ya,
            // antes de recargar o navegar, para que un fallo posterior
            // no se reporte como «no se pudo guardar» ni reintentar
            // cree un duplicado con Id nuevo.
            if (!editing)
            {
                await _playlistStore.SetActiveAsync(saved.Id, cancellationToken);
                _logService.LogInfo("Lista", $"Lista guardada y activada: {saved.Name}, {entries} entradas, EPG {EpgModeLabel(epgMode)}.");
                ResetForm();
                StatusMessage = $"Lista guardada y activada: {saved.Name}.";
                try
                {
                    await LoadSavedPlaylistsCoreAsync(cancellationToken);
                    await _channelsViewModel.ReloadAsync(cancellationToken);
                    await _navigation.GoToAsync("//ChannelsPage");
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    StatusMessage = $"Lista guardada y activada: {saved.Name}. No se pudo abrir Canales.";
                    LogSaveAndLoadFailed(ex);
                }

                return;
            }

            // Edición guardada (pautas 65 y 72): si era la lista activa
            // se recarga su contenido y el enriquecimiento usa la
            // fuente EPG nueva del formulario (la guía cacheada solo
            // vale si su SourceHash coincide con la fuente actual); si
            // no es la activa, no se recarga ni se descarga su guía y
            // la activa sigue como estaba. Sin ScheduleEpgRefresh
            // desde el formulario: ReloadAsync ya enriquece.
            _logService.LogInfo("Lista", $"Lista editada: {saved.Name}, {entries} entradas, EPG {EpgModeLabel(epgMode)}.");
            ResetForm();
            StatusMessage = $"Lista actualizada: {saved.Name}.";
            try
            {
                await LoadSavedPlaylistsCoreAsync(cancellationToken);
                if (activeBefore?.Id == saved.Id)
                {
                    await _channelsViewModel.ReloadAsync(cancellationToken);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                StatusMessage = $"Lista actualizada: {saved.Name}. No se pudo recargar su contenido.";
                LogSaveAndLoadFailed(ex);
            }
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
        if (IsBusy)
        {
            return;
        }

        // Activar otra lista la recarga (refresco) y la marca como
        // activa: el spinner se activa y se cede una vez para que se
        // pinte antes del trabajo pesado.
        IsBusy = true;
        try
        {
            await Task.Yield();
            await _playlistStore.SetActiveAsync(playlist.Id, cancellationToken);
            StatusMessage = $"Lista activa: {playlist.Name}.";
            _logService.LogInfo("Lista", $"Lista activada: {playlist.Name}.");
            try
            {
                await LoadSavedPlaylistsCoreAsync(cancellationToken);
                await _channelsViewModel.ReloadAsync(cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // La lista sí quedó activa; lo que falló fue recargar
                // su contenido, y el mensaje lo dice así.
                StatusMessage = $"Lista activa: {playlist.Name}. No se pudo recargar su contenido.";
                LogSetActiveFailed(ex);
                _logService.LogError("Lista", $"No se pudo recargar la lista activada: {playlist.Name}.", ex);
            }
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
        if (IsBusy)
        {
            return;
        }

        bool confirmed = await ConfirmDeleteAsync(
            "Borrar lista",
            $"¿Seguro que quieres borrar la lista «{playlist.Name}»? Se borrarán también su copia local y su guía EPG.");
        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await Task.Yield();
            SavedPlaylist? activeBefore = await _playlistStore.GetActiveAsync(cancellationToken);
            bool wasActive = activeBefore?.Id == playlist.Id;
            await _playlistStore.DeleteAsync(playlist.Id, cancellationToken);

            // Borrar la lista borra también su copia local (pauta 67),
            // salvo que otra lista guardada comparta la misma URL y
            // su copia.
            IReadOnlyList<SavedPlaylist> remaining = await _playlistStore.GetAllAsync(cancellationToken);
            if (!remaining.Any(other => other.Url == playlist.Url))
            {
                await _playlistCacheStore.DeleteAsync(playlist.Url, cancellationToken);
            }

            // Borrar la lista borra también su guía EPG y su matching
            // guardados (pauta 69): no quedan copias huérfanas.
            if (_epgGuideStore is not null)
            {
                await _epgGuideStore.DeleteAsync(playlist.Id, cancellationToken);
            }

            if (_epgMatchStore is not null)
            {
                await _epgMatchStore.DeleteAsync(playlist.Id, cancellationToken);
            }

            // Si se estaba editando esta lista, el formulario se
            // limpia: guardar la resucitaría con el mismo Id.
            if (EditingPlaylistId == playlist.Id)
            {
                ResetForm();
            }

            await LoadSavedPlaylistsCoreAsync(cancellationToken);
            StatusMessage = $"Lista borrada: {playlist.Name}.";

            // Si era la activa, su contenido no puede seguir cargado
            // en Canales como si nada: se recarga (sin lista activa,
            // la app muestra ese estado).
            if (wasActive)
            {
                await _channelsViewModel.ReloadAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudo borrar la lista.";
            LogDeleteFailed(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Etiqueta del modo EPG para el registro: solo el modo y el
    // nombre de la lista, nunca la URL de la guía (pauta 72).
    private static string EpgModeLabel(EpgSourceMode mode) =>
        mode == EpgSourceMode.Custom ? "custom" : "por defecto";

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the saved playlists.")]
    private partial void LogLoadSavedPlaylistsFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to save and load the playlist.")]
    private partial void LogSaveAndLoadFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to set the active playlist.")]
    private partial void LogSetActiveFailed(Exception exception);

    [LoggerMessage(EventId = 4, Level = LogLevel.Error, Message = "Failed to delete the playlist.")]
    private partial void LogDeleteFailed(Exception exception);
}
