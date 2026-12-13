using System.ComponentModel;
using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Epg;
using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly PlaylistService _playlistService;
    private readonly IPlaylistStore _playlistStore;
    private readonly IFavouriteStore _favouriteStore;
    private readonly IHistoryStore _historyStore;
    private readonly IAppSettingsStore _appSettingsStore;
    private readonly ILogger<SettingsViewModel> _logger;
    private readonly IEpgService _epgService;
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore;
    private readonly ILogService _logService;
    private readonly ChannelsViewModel? _channelsViewModel;
    private readonly IPlaylistCacheStore _playlistCacheStore;
    private bool _loadingSettings;

    // Suscripción a los cambios de la lista cargada en memoria (pauta
    // 66): el contador de canales se refresca cuando cambia la lista
    // activa o se recarga su contenido, también si Ajustes ya está en
    // pantalla. La página se desuscribe al desaparecer y la carga al
    // aparecer vuelve a suscribir, para no acumular suscripciones de
    // ViewModels transitorios sobre el singleton.
    private bool _subscribedToChannels;
    private int _countsRefreshSequence;

    // Spinner con contador: guardar la URL o cambiar de modo llama a
    // refrescar la guía, y el overlay solo se baja cuando termina la
    // última operación.
    private int _busyCount;

    // Lista activa y su configuración de EPG (pauta 69): la sección
    // de EPG de Ajustes edita la de la lista activa, y lo dice con su
    // nombre. Nunca se muestra la URL derivada, que lleva credenciales.
    private EpgSourceMode _epgSourceMode = IAppSettingsStore.DefaultEpgSourceMode;
    private SavedPlaylist? _activePlaylist;
    private bool _epgDefaultUnavailableShown;
    private Task _pendingEpgSourceModeTask = Task.CompletedTask;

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
        _epgService = dependencies.EpgService;
        _epgDiagnosticsStore = dependencies.EpgDiagnosticsStore;
        _logService = dependencies.LogService;
        _channelsViewModel = dependencies.ChannelsViewModel;
        _playlistCacheStore = dependencies.PlaylistCacheStore ?? NullPlaylistCacheStore.Instance;
        EnsureChannelsSubscription();
    }

    private void BeginBusy()
    {
        _busyCount++;
        IsBusy = true;
    }

    private void EndBusy()
    {
        _busyCount--;
        IsBusy = _busyCount > 0;
    }

    private void EnsureChannelsSubscription()
    {
        if (_channelsViewModel is null || _subscribedToChannels)
        {
            return;
        }

        _channelsViewModel.PropertyChanged += OnChannelsPropertyChanged;
        _subscribedToChannels = true;
    }

    // La página lo llama al desaparecer (pauta 66): este ViewModel es
    // transitorio y ChannelsViewModel singleton, así que sin
    // desuscribirse cada visita a Ajustes dejaría una suscripción
    // viva. Al volver a aparecer, LoadAsync vuelve a suscribir.
    public void DetachFromChannels()
    {
        if (_channelsViewModel is null || !_subscribedToChannels)
        {
            return;
        }

        _channelsViewModel.PropertyChanged -= OnChannelsPropertyChanged;
        _subscribedToChannels = false;
    }

    // La lista cargada en memoria cambió (otra lista activa o la misma
    // recargada): los contadores se refrescan aunque Ajustes ya esté
    // en pantalla, sin esperar a salir y volver a entrar (pauta 66).
    private void OnChannelsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(ChannelsViewModel.ChannelCount) or nameof(ChannelsViewModel.ActivePlaylistId)))
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(RefreshCountsAsync(), _logger);
    }

    private async Task RefreshCountsAsync()
    {
        // ActivePlaylistId y ChannelCount cambian seguidos al aplicar
        // una lista: solo el último refresco aplica sus contadores.
        int sequence = ++_countsRefreshSequence;
        SavedPlaylist? active = await _playlistStore.GetActiveAsync(CancellationToken.None);
        int channelCount = await CountActiveChannelsAsync(active, CancellationToken.None);
        int savedPlaylistCount = (await _playlistStore.GetAllAsync(CancellationToken.None)).Count;
        int favouriteCount = (await _favouriteStore.GetAllAsync(CancellationToken.None)).Count;
        int historyCount = (await _historyStore.GetRecentAsync(CancellationToken.None)).Count;
        if (sequence != _countsRefreshSequence)
        {
            return;
        }

        await LoadEpgConfigAsync(active, CancellationToken.None);
        ChannelCount = channelCount;
        SavedPlaylistCount = savedPlaylistCount;
        FavouriteCount = favouriteCount;
        HistoryCount = historyCount;
    }

    // Nº de canales de la lista activa sin descargar nada (pautas 53,
    // 66 y 67): si la lista en memoria es la activa, su contador; si
    // en memoria sigue la anterior (la recarga de la nueva aún no
    // terminó o falló, p. ej. HTTP 429), el de la copia local de la
    // activa, nunca el de la lista anterior. Sin ChannelsViewModel
    // (tests) se descarga como antes.
    private async Task<int> CountActiveChannelsAsync(SavedPlaylist? active, CancellationToken cancellationToken)
    {
        if (active is null)
        {
            return 0;
        }

        if (_channelsViewModel is not null)
        {
            if (_channelsViewModel.ActivePlaylistId == active.Id)
            {
                return _channelsViewModel.ChannelCount;
            }

            int? cachedCount = await _playlistCacheStore.GetEntryCountAsync(active.Url, cancellationToken);
            return cachedCount ?? 0;
        }

        Result<PlaylistCatalog> result = await _playlistService.LoadSavedAsync(active, PlaylistCatalogOptions.Default, cancellationToken);
        return result is { IsSuccess: true, Value: not null } ? result.Value.EntryCount : 0;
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

    // Ocultar los canales separadores (ristras de "#" o "="), por defecto.
    [ObservableProperty]
    private bool _hideSeparators = true;

    // Agrupar los canales repetidos (variantes HD/FHD, opción A/B...),
    // por defecto.
    [ObservableProperty]
    private bool _groupChannels = true;

    // Ocultar los grupos de contenido para adultos (pauta 40), por
    // defecto DESACTIVADO: con el ajuste apagado se ve todo como ahora.
    [ObservableProperty]
    private bool _hideAdultContent = IAppSettingsStore.DefaultHideAdultContent;

    // Registros de depuración (pauta 47): escribir el log de la app en
    // un fichero compartible, por defecto DESACTIVADO.
    [ObservableProperty]
    private bool _debugLoggingEnabled = IAppSettingsStore.DefaultDebugLoggingEnabled;

    [ObservableProperty]
    private string? _debugLogStatusMessage;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _appVersion = string.Empty;

    // Fuente de la EPG (pauta 60): «Por defecto» usa la guía del
    // servidor de la lista activa y no muestra el campo de URL;
    // «Custom» muestra el campo para editar la URL, como hasta ahora.
    // Por defecto viene «Por defecto».
    private const string DefaultEpgSourceLabel = "Por defecto";
    private const string CustomEpgSourceLabel = "Custom";

    public IReadOnlyList<string> EpgSourceModeOptions { get; } = [DefaultEpgSourceLabel, CustomEpgSourceLabel];

    [ObservableProperty]
    private string _selectedEpgSourceMode = DefaultEpgSourceLabel;

    [ObservableProperty]
    private bool _isCustomEpgSource;

    public bool IsDefaultEpgSource => !IsCustomEpgSource;

    // Nombre de la lista cuya EPG se está editando (pauta 69): la
    // activa. Sin lista activa, la sección lo dice y no se puede editar.
    [ObservableProperty]
    private string _epgPlaylistName = "Sin lista activa";

    [ObservableProperty]
    private bool _hasActivePlaylist;

    // URL custom de la EPG de la lista activa (XMLTV). Al guardarla se
    // carga la guía de esa lista; también se puede refrescar desde
    // aquí en los dos modos.
    [ObservableProperty]
    private string _epgUrl = string.Empty;

    [ObservableProperty]
    private string? _epgStatusMessage;

    [ObservableProperty]
    private string? _epgLastUpdated;

    // Clave API de TMDB, puesta por cada usuario que quiera información
    // extra de películas y series. Sin clave no hay matching TMDB.
    [ObservableProperty]
    private string _tmdbApiKey = string.Empty;

    [ObservableProperty]
    private string? _tmdbStatusMessage;

    // Periodicidad de actualización de la EPG, en horas (24 h por defecto).
    // Opciones que se ofrecen en Ajustes.
    public IReadOnlyList<int> EpgRefreshIntervalOptions { get; } = [6, 12, 24, 48, 168];

    [ObservableProperty]
    private int _epgRefreshIntervalHours = IAppSettingsStore.DefaultEpgRefreshIntervalHours;

    // Política de refresco de la lista (pauta 53): intervalo de
    // actualización en horas (5 h por defecto) y refrescar al arrancar,
    // desactivado por defecto. Opciones que se ofrecen en Ajustes.
    public IReadOnlyList<int> PlaylistRefreshIntervalOptions { get; } = [1, 3, 5, 12, 24];

    [ObservableProperty]
    private int _playlistRefreshIntervalHours = IAppSettingsStore.DefaultPlaylistRefreshIntervalHours;

    [ObservableProperty]
    private bool _refreshPlaylistOnStartup = IAppSettingsStore.DefaultRefreshPlaylistOnStartup;

    [ObservableProperty]
    private string? _playlistStatusMessage;

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        // Al aparecer, Ajustes vuelve a escuchar los cambios de la
        // lista cargada (pauta 66; al desaparecer se desuscribe).
        EnsureChannelsSubscription();

        // Ajustes es una vista ligera, pero el spinner se ve igualmente
        // al aparecer: se activa y se cede una vez antes de cargar.
        BeginBusy();
        try
        {
            await Task.Yield();
            bool resetFilters = await _appSettingsStore.GetResetFiltersOnTabChangeAsync(cancellationToken);
            bool hideSeparators = await _appSettingsStore.GetHideSeparatorsAsync(cancellationToken);
            bool groupChannels = await _appSettingsStore.GetGroupChannelsAsync(cancellationToken);
            bool hideAdultContent = await _appSettingsStore.GetHideAdultContentAsync(cancellationToken);
            int epgRefreshIntervalHours = await _appSettingsStore.GetEpgRefreshIntervalHoursAsync(cancellationToken);
            int playlistRefreshIntervalHours = await _appSettingsStore.GetPlaylistRefreshIntervalHoursAsync(cancellationToken);
            bool refreshPlaylistOnStartup = await _appSettingsStore.GetRefreshPlaylistOnStartupAsync(cancellationToken);
            bool debugLoggingEnabled = await _appSettingsStore.GetDebugLoggingEnabledAsync(cancellationToken);
            _loadingSettings = true;
            try
            {
                ResetFiltersOnTabChange = resetFilters;
                HideSeparators = hideSeparators;
                GroupChannels = groupChannels;
                HideAdultContent = hideAdultContent;
                EpgRefreshIntervalHours = epgRefreshIntervalHours;
                PlaylistRefreshIntervalHours = playlistRefreshIntervalHours;
                RefreshPlaylistOnStartup = refreshPlaylistOnStartup;
                DebugLoggingEnabled = debugLoggingEnabled;
            }
            finally
            {
                _loadingSettings = false;
            }

            // El servicio de logs se sincroniza con el ajuste cada vez
            // que se abren los Ajustes, por si el ajuste cambió fuera de
            // esta vista (al arrancar ya se sincronizó en App).
            _logService.SetEnabled(debugLoggingEnabled);

            IReadOnlyList<SavedPlaylist> saved = await _playlistStore.GetAllAsync(cancellationToken);
            SavedPlaylistCount = saved.Count;
            SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);

            // Con la política de refresco (pauta 53), abrir Ajustes no
            // debe descargar la lista solo para contar canales, y el
            // contador es siempre el de la lista activa, nunca el de
            // la anterior que siga en memoria (pauta 66).
            ChannelCount = await CountActiveChannelsAsync(active, cancellationToken);

            FavouriteCount = (await _favouriteStore.GetAllAsync(cancellationToken)).Count;
            HistoryCount = (await _historyStore.GetRecentAsync(cancellationToken)).Count;

            await LoadEpgConfigAsync(active, cancellationToken);
            TmdbApiKey = await _appSettingsStore.GetTmdbApiKeyAsync(cancellationToken) ?? string.Empty;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "The settings could not be loaded.";
            LogLoadFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    [RelayCommand]
    private async Task SaveEpgUrlAsync(CancellationToken cancellationToken)
    {
        // Guardar la URL y cargar la guía es trabajo pesado (descarga):
        // el spinner se activa y se cede una vez para que se pinte.
        BeginBusy();
        try
        {
            await Task.Yield();
            if (_activePlaylist is null)
            {
                EpgStatusMessage = "EPG no disponible: no hay lista activa. Elige una lista en «Mis listas».";
                return;
            }

            string? customUrl = string.IsNullOrWhiteSpace(EpgUrl) ? null : EpgUrl.Trim();
            if (customUrl is not null && !IsValidEpgUrl(customUrl))
            {
                EpgStatusMessage = EpgErrors.InvalidUrl.Message;
                return;
            }

            _activePlaylist = _activePlaylist with { EpgCustomUrl = customUrl };
            await _playlistStore.SaveAsync(_activePlaylist, cancellationToken);

            if (customUrl is null)
            {
                EpgStatusMessage = "URL de EPG borrada.";
                EpgLastUpdated = "EPG no cargada.";
                _logService.LogInfo("EPG", $"URL de EPG borrada para la lista {_activePlaylist.Name}.");
                _channelsViewModel?.ScheduleEpgRefresh();
                return;
            }

            EpgStatusMessage = "URL de EPG guardada. Cargando la guía…";
            await RefreshEpgAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            EpgStatusMessage = "No se pudo guardar la URL de la EPG.";
            LogSaveEpgUrlFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    [RelayCommand]
    private async Task RefreshEpgAsync(CancellationToken cancellationToken)
    {
        // Refrescar la guía descarga el documento XMLTV: el spinner se
        // activa y se cede una vez para que se pinte antes del trabajo.
        BeginBusy();
        try
        {
            await Task.Yield();
            if (_activePlaylist is null)
            {
                EpgStatusMessage = "EPG no disponible: no hay lista activa. Elige una lista en «Mis listas».";
                EpgLastUpdated = "EPG no cargada.";
                return;
            }

            Result<EpgGuide> result = await _epgService.RefreshAsync(_activePlaylist, cancellationToken);
            if (result is { IsSuccess: true, Value: not null })
            {
                EpgStatusMessage = "EPG actualizada.";
                EpgLastUpdated = $"EPG actualizada: {result.Value.LoadedAt:dd/MM/yyyy HH:mm}.";
                _epgDefaultUnavailableShown = false;
                _logService.LogInfo("EPG", $"EPG actualizada: {result.Value.ProgrammesByChannel.Count} canales, {result.Value.ProgrammesByChannel.Values.Sum(programmes => programmes.Count)} programas.");
            }
            else
            {
                EpgStatusMessage = result.DomainError?.Message ?? "No se pudo refrescar la guía.";
                _epgDefaultUnavailableShown = result.DomainError?.Code == "epg.default_not_available";
                DateTimeOffset? lastUpdated = await _epgService.GetLastUpdatedAsync(_activePlaylist, cancellationToken);
                EpgLastUpdated = lastUpdated is null ? "EPG no cargada." : $"EPG actualizada: {lastUpdated:dd/MM/yyyy HH:mm}.";
                _logService.LogWarning("EPG", $"No se pudo refrescar la EPG: {result.DomainError?.Message ?? "sin detalle"}.");
            }

            // La guía nueva (o su ausencia, si la fuente no está
            // disponible) se reaplica a los canales ya cargados.
            _channelsViewModel?.ScheduleEpgRefresh();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            EpgStatusMessage = "No se pudo refrescar la guía.";
            LogRefreshEpgFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    // Fuerza la descarga de la lista activa aunque la caché esté vigente
    // (pauta 53). El refresco en sí lo hace ChannelsViewModel; aquí solo
    // se muestra el resultado y se actualiza el contador de canales.
    [RelayCommand]
    private async Task RefreshPlaylistAsync(CancellationToken cancellationToken)
    {
        if (_channelsViewModel is null)
        {
            PlaylistStatusMessage = "La lista no se pudo refrescar.";
            return;
        }

        // Refrescar la lista descarga y parsea: el spinner se activa y se
        // cede una vez para que se pinte antes del trabajo.
        BeginBusy();
        try
        {
            await Task.Yield();
            await _channelsViewModel.RefreshPlaylistAsync(cancellationToken);
            SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);
            ChannelCount = await CountActiveChannelsAsync(active, cancellationToken);
            PlaylistStatusMessage = string.IsNullOrWhiteSpace(_channelsViewModel.ErrorMessage)
                ? "Lista actualizada."
                : _channelsViewModel.ErrorMessage;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            PlaylistStatusMessage = "The playlist could not be refreshed.";
            LogRefreshPlaylistFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    // Guarda la clave API de TMDB puesta por el usuario. Vacía la borra:
    // sin clave, las películas y series muestran solo la información de
    // la lista, sin matching TMDB. Guardar en Preferences es inmediato,
    // así que no necesita spinner.
    [RelayCommand]
    private async Task SaveTmdbApiKeyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _appSettingsStore.SaveTmdbApiKeyAsync(string.IsNullOrWhiteSpace(TmdbApiKey) ? null : TmdbApiKey.Trim(), cancellationToken);
            TmdbStatusMessage = string.IsNullOrWhiteSpace(TmdbApiKey) ? "Clave de TMDB borrada." : "Clave de TMDB guardada.";
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            TmdbStatusMessage = "The TMDB API key could not be saved.";
            LogSaveTmdbApiKeyFailed(ex);
        }
    }

    // Comparte el registro de diagnóstico del matching EPG con el Share
    // del sistema. Si aún no hay registro (la lista no se ha enriquecido
    // con la EPG), lo dice en el estado en vez de abrir el Share vacío.
    [RelayCommand]
    private async Task ShareEpgDiagnosticsAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!await _epgDiagnosticsStore.ExistsAsync(cancellationToken))
            {
                EpgStatusMessage = "Aún no hay registro de la EPG.";
                return;
            }

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Registro EPG",
                File = new ShareFile(_epgDiagnosticsStore.FilePath),
            });
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            EpgStatusMessage = "No se pudo compartir el registro EPG.";
            LogShareEpgDiagnosticsFailed(ex);
        }
    }

    // Comparte el registro de depuración con el Share del sistema. Si
    // aún no hay registro (los registros están desactivados o todavía no
    // se escribió nada), lo dice en el estado en vez de abrir el Share
    // vacío.
    [RelayCommand]
    private async Task ShareDebugLogAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!await _logService.ExistsAsync(cancellationToken))
            {
                DebugLogStatusMessage = "Aún no hay registro de depuración.";
                return;
            }

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Registro de depuración",
                File = new ShareFile(_logService.FilePath),
            });
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            DebugLogStatusMessage = "The debug log could not be shared.";
            LogShareDebugLogFailed(ex);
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
        // Licencia (pauta 50): la app distribuida es GPL-3.0 porque
        // incluye la extensión FFmpeg de Media3 (Jellyfin, GPL-3.0) para
        // decodificar AC-3/E-AC-3 por software; el fuente está en el
        // repo público. Decisión de David del 2026-12-10.
        StatusMessage = $"Ami IPTV {AppVersion} para Android, con AmiIptvParser. Incluye la extensión FFmpeg de Media3 (Jellyfin, GPL-3.0): código fuente en https://github.com/amian84/amiiptvplayer-android.";
        return Task.CompletedTask;
    }

    partial void OnIsCustomEpgSourceChanged(bool value) =>
        OnPropertyChanged(nameof(IsDefaultEpgSource));

    // Cambio de fuente EPG (pauta 60): se guarda el modo y se recarga
    // la guía de la fuente nueva, con spinner. En modo por defecto sin
    // lista Xtream no se descarga nada y queda el aviso en español.
    partial void OnSelectedEpgSourceModeChanged(string value)
    {
        if (_loadingSettings)
        {
            return;
        }

        _epgSourceMode = value == CustomEpgSourceLabel
            ? EpgSourceMode.Custom
            : EpgSourceMode.Default;
        IsCustomEpgSource = _epgSourceMode == EpgSourceMode.Custom;
        Task task = ChangeEpgSourceModeAsync(_epgSourceMode);
        _pendingEpgSourceModeTask = task;
        _ = SafeFireAndForget.RunAsync(
            task,
            _logger,
            _ => EpgStatusMessage = "No se pudo cambiar la fuente de la EPG.");
    }

    // Espera a que el último cambio de fuente EPG haya terminado, igual
    // que WhenEpgEnrichedAsync en ChannelsViewModel.
    public async Task WhenEpgSourceModeChangedAsync()
    {
        Task pending;
        do
        {
            pending = _pendingEpgSourceModeTask;
            await pending;
        }
        while (!ReferenceEquals(pending, _pendingEpgSourceModeTask));
    }

    private async Task ChangeEpgSourceModeAsync(EpgSourceMode mode)
    {
        BeginBusy();
        try
        {
            await Task.Yield();
            if (_activePlaylist is null)
            {
                EpgStatusMessage = "EPG no disponible: no hay lista activa. Elige una lista en «Mis listas».";
                return;
            }

            _activePlaylist = _activePlaylist with { EpgMode = mode };
            await _playlistStore.SaveAsync(_activePlaylist, CancellationToken.None);
            _logService.LogInfo(
                "EPG",
                mode == EpgSourceMode.Custom
                    ? $"Fuente de la EPG de la lista {_activePlaylist.Name}: custom."
                    : $"Fuente de la EPG de la lista {_activePlaylist.Name}: por defecto.");
            await RefreshEpgAsync(CancellationToken.None);
            UpdateEpgAvailabilityStatus();
        }
        catch (Exception ex)
        {
            EpgStatusMessage = "No se pudo cambiar la fuente de la EPG.";
            LogChangeEpgSourceModeFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    // Configuración de EPG de la lista activa (pauta 69) en la
    // sección de Ajustes: su nombre, su modo, su URL custom y cuándo
    // se actualizó su guía. Al cambiar de lista activa con Ajustes en
    // pantalla, la sección pasa a editar la EPG de la nueva.
    private async Task LoadEpgConfigAsync(SavedPlaylist? active, CancellationToken cancellationToken)
    {
        _activePlaylist = active;
        HasActivePlaylist = active is not null;
        EpgPlaylistName = active is null ? "Sin lista activa" : $"Lista activa: {active.Name}";
        _epgSourceMode = active is null ? EpgSourceMode.Default : EpgSource.ModeFor(active);
        _loadingSettings = true;
        try
        {
            SelectedEpgSourceMode = _epgSourceMode == EpgSourceMode.Custom
                ? CustomEpgSourceLabel
                : DefaultEpgSourceLabel;
            IsCustomEpgSource = _epgSourceMode == EpgSourceMode.Custom;
            EpgUrl = active is null ? string.Empty : EpgSource.CustomUrlFor(active) ?? string.Empty;
        }
        finally
        {
            _loadingSettings = false;
        }

        DateTimeOffset? lastUpdated = active is null
            ? null
            : await _epgService.GetLastUpdatedAsync(active, cancellationToken);
        EpgLastUpdated = lastUpdated is null ? "EPG no cargada." : $"EPG actualizada: {lastUpdated:dd/MM/yyyy HH:mm}.";
        UpdateEpgAvailabilityStatus();
    }

    private static bool IsValidEpgUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    // Aviso en español cuando la EPG por defecto no está disponible:
    // sin lista activa o con una lista sin datos de acceso Xtream no
    // hay guía que descargar hasta que haya lista válida o se pase a
    // custom. Nunca se muestra la URL derivada.
    private void UpdateEpgAvailabilityStatus()
    {
        if (_epgSourceMode == EpgSourceMode.Custom
            || EpgSource.DeriveDefaultUrl(_activePlaylist?.Url) is not null)
        {
            if (_epgDefaultUnavailableShown)
            {
                EpgStatusMessage = null;
                _epgDefaultUnavailableShown = false;
            }

            return;
        }

        EpgStatusMessage = _activePlaylist is null
            ? "EPG por defecto no disponible: no hay lista activa. Elige una lista o usa EPG custom."
            : "EPG por defecto no disponible: la lista activa no trae usuario y contraseña de Xtream. Usa EPG custom.";
        _epgDefaultUnavailableShown = true;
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

    partial void OnHideSeparatorsChanged(bool value)
    {
        if (_loadingSettings)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SaveHideSeparatorsAsync(value, CancellationToken.None),
            _logger,
            _ => StatusMessage = "The setting could not be saved.");
    }

    partial void OnGroupChannelsChanged(bool value)
    {
        if (_loadingSettings)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SaveGroupChannelsAsync(value, CancellationToken.None),
            _logger,
            _ => StatusMessage = "The setting could not be saved.");
    }

    partial void OnHideAdultContentChanged(bool value)
    {
        if (_loadingSettings)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SaveHideAdultContentAsync(value, CancellationToken.None),
            _logger,
            _ => StatusMessage = "The setting could not be saved.");
    }

    // Interruptor de registros de depuración (pauta 47): guarda el
    // ajuste y activa/desactiva el servicio de logs en el momento. Al
    // desactivar se escribe primero la línea de desactivación y luego
    // se apaga, para que quede constancia; al activar se enciende
    // primero y luego se escribe la línea.
    partial void OnDebugLoggingEnabledChanged(bool value)
    {
        if (_loadingSettings)
        {
            return;
        }

        if (value)
        {
            _logService.SetEnabled(true);
            _logService.LogInfo("Ajustes", "Registros de depuración activados.");
        }
        else
        {
            _logService.LogInfo("Ajustes", "Registros de depuración desactivados.");
            _logService.SetEnabled(false);
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SaveDebugLoggingEnabledAsync(value, CancellationToken.None),
            _logger,
            _ => StatusMessage = "The setting could not be saved.");
    }

    partial void OnEpgRefreshIntervalHoursChanged(int value)
    {
        if (_loadingSettings)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SaveEpgRefreshIntervalHoursAsync(value, CancellationToken.None),
            _logger,
            _ => StatusMessage = "The setting could not be saved.");
    }

    partial void OnPlaylistRefreshIntervalHoursChanged(int value)
    {
        if (_loadingSettings)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SavePlaylistRefreshIntervalHoursAsync(value, CancellationToken.None),
            _logger,
            _ => StatusMessage = "The setting could not be saved.");
    }

    partial void OnRefreshPlaylistOnStartupChanged(bool value)
    {
        if (_loadingSettings)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SaveRefreshPlaylistOnStartupAsync(value, CancellationToken.None),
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

    [LoggerMessage(EventId = 6, Level = LogLevel.Error, Message = "Failed to save the EPG URL.")]
    private partial void LogSaveEpgUrlFailed(Exception exception);

    [LoggerMessage(EventId = 7, Level = LogLevel.Error, Message = "Failed to refresh the EPG.")]
    private partial void LogRefreshEpgFailed(Exception exception);

    [LoggerMessage(EventId = 8, Level = LogLevel.Error, Message = "Failed to share the EPG diagnostics file.")]
    private partial void LogShareEpgDiagnosticsFailed(Exception exception);

    [LoggerMessage(EventId = 9, Level = LogLevel.Error, Message = "Failed to save the TMDB API key.")]
    private partial void LogSaveTmdbApiKeyFailed(Exception exception);

    [LoggerMessage(EventId = 10, Level = LogLevel.Error, Message = "Failed to share the debug log file.")]
    private partial void LogShareDebugLogFailed(Exception exception);

    [LoggerMessage(EventId = 11, Level = LogLevel.Error, Message = "Failed to refresh the playlist.")]
    private partial void LogRefreshPlaylistFailed(Exception exception);

    [LoggerMessage(EventId = 12, Level = LogLevel.Error, Message = "Failed to change the EPG source mode.")]
    private partial void LogChangeEpgSourceModeFailed(Exception exception);
}
