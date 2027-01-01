using System.ComponentModel;
using System.Text;
using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Configuration;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Application.Themes;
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
    private readonly IPlayerSettingsStore? _playerSettingsStore;
    private readonly ILogger<SettingsViewModel> _logger;
    private readonly IEpgService _epgService;
    private readonly IEpgDiagnosticsStore _epgDiagnosticsStore;
    private readonly ILogService _logService;
    private readonly ChannelsViewModel? _channelsViewModel;
    private readonly IPlaylistCacheStore _playlistCacheStore;
    private readonly INotificationService _notificationService;
    private readonly ConfigurationTransferService? _configurationTransfer;
    private readonly ThemeService? _themeService;
    private readonly IExportedConfigurationFileStore _exportedConfigurationFile;

    // El fichero exportado en esta visita a Ajustes no se borra al
    // recargar la página (p. ej. al volver del Share del sistema,
    // la app destino puede no haberlo leído aún): el borrado es al
    // entrar en Ajustes, no tras exportar. Al salir de la página
    // (DetachFromChannels) la marca se limpia y la próxima entrada
    // sí lo borra (decisión de David del 2026-12-16, OQ-2).
    private bool _configurationExportedInVisit;
    private bool _loadingSettings;

    // Refrescos manuales en segundo plano (pauta 73): sin spinner ni
    // bloquear la UI; la tarea se guarda para quien puede esperar
    // (tests) y el guard evita lanzar dos descargas a la vez.
    private Task _pendingEpgRefreshTask = Task.CompletedTask;
    private Task _pendingPlaylistRefreshTask = Task.CompletedTask;
    private bool _epgRefreshing;
    private bool _playlistRefreshing;

    // Suscripción a los cambios de la lista cargada en memoria (pauta
    // 66): el contador de canales se refresca cuando cambia la lista
    // activa o se recarga su contenido, también si Ajustes ya está en
    // pantalla. La página se desuscribe al desaparecer y la carga al
    // aparecer vuelve a suscribir, para no acumular suscripciones de
    // ViewModels transitorios sobre el singleton.
    private bool _subscribedToChannels;
    private int _countsRefreshSequence;

    // Spinner con contador: el overlay solo se baja cuando termina la
    // última operación en curso (cargar Ajustes, refrescar la guía…).
    private int _busyCount;

    // Lista activa para la sección de EPG (pautas 69 y 72): aquí ya no
    // se edita su configuración (eso vive en el formulario de
    // «Mis listas»); solo se muestra su nombre, el estado de su guía y
    // se refresca. Nunca se muestra la URL derivada, que lleva
    // credenciales.
    private SavedPlaylist? _activePlaylist;
    private bool _epgAvailabilityWarningShown;

    public SettingsViewModel(SettingsViewModelDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        _playlistService = dependencies.PlaylistService;
        _playlistStore = dependencies.PlaylistStore;
        _favouriteStore = dependencies.FavouriteStore;
        _historyStore = dependencies.HistoryStore;
        _appSettingsStore = dependencies.AppSettingsStore;
        _playerSettingsStore = dependencies.PlayerSettingsStore;
        _logger = dependencies.Logger;
        _appVersion = dependencies.AppVersion;
        _epgService = dependencies.EpgService;
        _epgDiagnosticsStore = dependencies.EpgDiagnosticsStore;
        _logService = dependencies.LogService;
        _channelsViewModel = dependencies.ChannelsViewModel;
        _playlistCacheStore = dependencies.PlaylistCacheStore ?? NullPlaylistCacheStore.Instance;
        _notificationService = dependencies.NotificationService ?? NullNotificationService.Instance;
        _configurationTransfer = dependencies.ConfigurationTransfer;
        _themeService = dependencies.ThemeService;
        _exportedConfigurationFile = dependencies.ExportedConfigurationFile
            ?? NullExportedConfigurationFileStore.Instance;
        EnsureChannelsSubscription();
    }

    // Confirmación antes de borrar el historial (decisión David
    // 2026-12-13): diálogo del Shell; sustituible en tests.
    public Func<string, string, Task<bool>> ConfirmDeleteAsync { get; set; } =
        static async (title, message) =>
            Shell.Current is null
            || await Shell.Current.DisplayAlertAsync(title, message, "Borrar", "Cancelar");

    // Confirmación antes de importar configuración: importar
    // sustituye listas, ajustes, favoritos e historial actuales.
    // Sustituible en tests.
    public Func<string, string, Task<bool>> ConfirmImportAsync { get; set; } =
        static async (title, message) =>
            Shell.Current is null
            || await Shell.Current.DisplayAlertAsync(title, message, "Importar", "Cancelar");

    // Compartir el fichero de configuración exportado con el Share
    // del sistema; sustituible en tests (Share.Default es estático).
    public Func<string, Task> ShareConfigurationFileAsync { get; set; } =
        static path => Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = "Configuración de AmiIptvPlayer",
            File = new ShareFile(path),
        });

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
        // Al salir de Ajustes termina la visita: la próxima entrada
        // borra el fichero exportado que quede en caché (OQ-2).
        _configurationExportedInVisit = false;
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

        // La sección EPG espera la última actualización de la guía:
        // si mientras tanto llegó un refresco más nuevo, este ya no
        // aplica ni la sección ni los contadores.
        await LoadEpgConfigAsync(
            active,
            CancellationToken.None,
            () => sequence == _countsRefreshSequence);
        if (sequence != _countsRefreshSequence)
        {
            return;
        }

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

    // Reproductor (pauta 51): idioma de audio preferido (español
    // por defecto), subtítulos preferidos (desactivados por
    // defecto), autorreproducir al volver a Inicio (desactivado:
    // se queda en pausa) y siguiente capítulo automático (sí).
    // Opciones ligadas desde XAML como propiedades de instancia.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound from XAML as an instance property.")]
    public IReadOnlyList<TrackLanguageOption> AudioLanguageOptions => TrackLanguages.AudioOptions;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound from XAML as an instance property.")]
    public IReadOnlyList<TrackLanguageOption> SubtitleLanguageOptions => TrackLanguages.SubtitleOptions;

    [ObservableProperty]
    private TrackLanguageOption _preferredAudioLanguage =
        TrackLanguages.AudioOptionFor(IAppSettingsStore.DefaultPreferredAudioLanguage);

    [ObservableProperty]
    private TrackLanguageOption _preferredSubtitleLanguage =
        TrackLanguages.SubtitleOptionFor(IAppSettingsStore.DefaultPreferredSubtitleLanguage);

    [ObservableProperty]
    private bool _autoPlayOnReturnHome = IAppSettingsStore.DefaultAutoPlayOnReturnHome;

    [ObservableProperty]
    private bool _autoPlayNextEpisode = IAppSettingsStore.DefaultAutoPlayNextEpisode;

    // Intervalo del doble toque en el vídeo (avance a la
    // derecha, retroceso a la izquierda), en segundos:
    // opciones que ofrece Ajustes, 10 por defecto.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound from XAML as an instance property.")]
    public IReadOnlyList<int> SeekIntervalOptions => IPlayerSettingsStore.SeekIntervalOptions;

    [ObservableProperty]
    private int _seekIntervalSeconds = IPlayerSettingsStore.DefaultSeekIntervalSeconds;

    [ObservableProperty]
    private string? _debugLogStatusMessage;

    [ObservableProperty]
    private string? _configurationStatusMessage;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _appVersion = string.Empty;

    // Nombre de la lista activa cuya guía se refresca aquí (pauta 72:
    // su configuración se edita en «Mis listas»). Sin lista activa, la
    // sección lo dice y el refresco va deshabilitado.
    [ObservableProperty]
    private string _epgPlaylistName = "Sin lista activa";

    [ObservableProperty]
    private bool _hasActivePlaylist;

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

    // Periodicidad global de actualización de la EPG, en horas (24 h
    // por defecto; pauta 72: se queda en Ajustes, no es por lista).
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
        // al aparecer: se activa antes de cargar (también cubre el
        // borrado del JSON exportado) y se cede una vez.
        BeginBusy();
        try
        {
            await DeleteExportedConfigurationIfNeededAsync(cancellationToken);
            await Task.Yield();
            bool resetFilters = await _appSettingsStore.GetResetFiltersOnTabChangeAsync(cancellationToken);
            bool hideSeparators = await _appSettingsStore.GetHideSeparatorsAsync(cancellationToken);
            bool groupChannels = await _appSettingsStore.GetGroupChannelsAsync(cancellationToken);
            bool hideAdultContent = await _appSettingsStore.GetHideAdultContentAsync(cancellationToken);
            int epgRefreshIntervalHours = await _appSettingsStore.GetEpgRefreshIntervalHoursAsync(cancellationToken);
            int playlistRefreshIntervalHours = await _appSettingsStore.GetPlaylistRefreshIntervalHoursAsync(cancellationToken);
            bool refreshPlaylistOnStartup = await _appSettingsStore.GetRefreshPlaylistOnStartupAsync(cancellationToken);
            bool debugLoggingEnabled = await _appSettingsStore.GetDebugLoggingEnabledAsync(cancellationToken);
            string preferredAudio = await _appSettingsStore.GetPreferredAudioLanguageAsync(cancellationToken);
            string preferredSubtitle = await _appSettingsStore.GetPreferredSubtitleLanguageAsync(cancellationToken);
            bool autoPlayOnReturnHome = await _appSettingsStore.GetAutoPlayOnReturnHomeAsync(cancellationToken);
            bool autoPlayNextEpisode = await _appSettingsStore.GetAutoPlayNextEpisodeAsync(cancellationToken);
            int seekIntervalSeconds = _playerSettingsStore is null
                ? IPlayerSettingsStore.DefaultSeekIntervalSeconds
                : await _playerSettingsStore.GetSeekIntervalSecondsAsync(cancellationToken);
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
                PreferredAudioLanguage = TrackLanguages.AudioOptionFor(preferredAudio);
                PreferredSubtitleLanguage = TrackLanguages.SubtitleOptionFor(preferredSubtitle);
                AutoPlayOnReturnHome = autoPlayOnReturnHome;
                AutoPlayNextEpisode = autoPlayNextEpisode;
                SeekIntervalSeconds = seekIntervalSeconds;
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
            StatusMessage = "No se pudieron cargar los ajustes.";
            LogLoadFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    // El JSON exportado contiene credenciales y no debe quedarse en
    // la caché privada: al abrir Ajustes se borra el de una
    // exportación anterior (decisión de David del 2026-12-16, OQ-2;
    // también se borra al arrancar, en App). Best-effort: un fallo
    // no rompe Ajustes ni enseña error. Si se exportó en esta misma
    // visita no se toca, porque la app destino del Share puede no
    // haberlo leído aún.
    private async Task DeleteExportedConfigurationIfNeededAsync(CancellationToken cancellationToken)
    {
        if (_configurationExportedInVisit)
        {
            return;
        }

        try
        {
            await _exportedConfigurationFile.DeleteAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogDeleteExportedConfigurationFailed(ex);
        }
    }

    // Refresco manual de la EPG sin bloquear la UI (pauta 73): va por
    // debajo, sin spinner; el estado dice que está actualizando y al
    // terminar se actualiza solo y queda apuntado en
    // «Notificaciones» (inicio, éxito o error). Un segundo toque
    // mientras descarga no lanza otra.
    [RelayCommand]
    private Task RefreshEpgAsync(CancellationToken cancellationToken)
    {
        if (_activePlaylist is null)
        {
            EpgStatusMessage = "EPG no disponible: no hay lista activa. Elige una lista en «Mis listas».";
            EpgLastUpdated = "EPG no cargada.";
            return Task.CompletedTask;
        }

        if (_epgRefreshing)
        {
            return Task.CompletedTask;
        }

        _epgRefreshing = true;
        EpgStatusMessage = "Actualizando la EPG en segundo plano…";
        Task task = RefreshEpgInBackgroundAsync(_activePlaylist);
        _pendingEpgRefreshTask = task;
        _ = SafeFireAndForget.RunAsync(task, _logger);
        return Task.CompletedTask;
    }

    public async Task WhenEpgRefreshCompletedAsync()
    {
        Task pending;
        do
        {
            pending = _pendingEpgRefreshTask;
            await pending;
        }
        while (!ReferenceEquals(pending, _pendingEpgRefreshTask));
    }

    private async Task RefreshEpgInBackgroundAsync(SavedPlaylist active)
    {
        _notificationService.Notify(
            NotificationLevel.Info,
            $"Iniciando la actualización de la EPG de «{active.Name}»…");
        try
        {
            Result<EpgGuide> result = await _epgService.RefreshAsync(active, CancellationToken.None);
            if (result is { IsSuccess: true, Value: not null })
            {
                EpgStatusMessage = "EPG actualizada.";
                EpgLastUpdated = $"EPG actualizada: {result.Value.LoadedAt:dd/MM/yyyy HH:mm}.";
                _epgAvailabilityWarningShown = false;
                _notificationService.Notify(
                    NotificationLevel.Success,
                    $"Actualización de la EPG de «{active.Name}» finalizada con éxito.");
                _logService.LogInfo("EPG", $"EPG actualizada: {result.Value.ProgrammesByChannel.Count} canales, {result.Value.ProgrammesByChannel.Values.Sum(programmes => programmes.Count)} programas.");
            }
            else
            {
                EpgStatusMessage = result.DomainError?.Message ?? "No se pudo refrescar la guía.";
                _epgAvailabilityWarningShown = result.DomainError?.Code is "epg.default_not_available" or "epg.not_configured";
                DateTimeOffset? lastUpdated = await _epgService.GetLastUpdatedAsync(active, CancellationToken.None);
                EpgLastUpdated = lastUpdated is null ? "EPG no cargada." : $"EPG actualizada: {lastUpdated:dd/MM/yyyy HH:mm}.";
                _notificationService.Notify(
                    NotificationLevel.Error,
                    $"No se pudo actualizar la EPG de «{active.Name}»: {EpgStatusMessage}");
                _logService.LogWarning("EPG", $"No se pudo refrescar la EPG: {result.DomainError?.Message ?? "sin detalle"}.");
            }

            // La guía nueva (o su ausencia, si la fuente no está
            // disponible) se reaplica a los canales ya cargados.
            _channelsViewModel?.ScheduleEpgRefresh();
        }
        catch (Exception ex)
        {
            EpgStatusMessage = "No se pudo refrescar la guía.";
            _notificationService.Notify(
                NotificationLevel.Error,
                $"No se pudo actualizar la EPG de «{active.Name}».");
            LogRefreshEpgFailed(ex);
        }
        finally
        {
            _epgRefreshing = false;
        }
    }

    // Fuerza la descarga de la lista activa aunque la caché esté
    // vigente (pauta 53), sin bloquear la UI (pauta 73): va por
    // debajo, sin spinner, y al terminar la pantalla se actualiza
    // sola y queda apuntado en «Notificaciones». El refresco en sí lo
    // hace ChannelsViewModel; aquí solo se muestra el resultado y se
    // actualiza el contador de canales.
    [RelayCommand]
    private Task RefreshPlaylistAsync(CancellationToken cancellationToken)
    {
        if (_channelsViewModel is null)
        {
            PlaylistStatusMessage = "La lista no se pudo refrescar.";
            return Task.CompletedTask;
        }

        if (_playlistRefreshing)
        {
            return Task.CompletedTask;
        }

        _playlistRefreshing = true;
        PlaylistStatusMessage = "Actualizando la lista en segundo plano…";
        Task task = RefreshPlaylistInBackgroundAsync(_channelsViewModel);
        _pendingPlaylistRefreshTask = task;
        _ = SafeFireAndForget.RunAsync(task, _logger);
        return Task.CompletedTask;
    }

    public async Task WhenPlaylistRefreshCompletedAsync()
    {
        Task pending;
        do
        {
            pending = _pendingPlaylistRefreshTask;
            await pending;
        }
        while (!ReferenceEquals(pending, _pendingPlaylistRefreshTask));
    }

    private async Task RefreshPlaylistInBackgroundAsync(ChannelsViewModel channelsViewModel)
    {
        try
        {
            string? error = await channelsViewModel.RefreshPlaylistInBackgroundAsync();
            SavedPlaylist? active = await _playlistStore.GetActiveAsync(CancellationToken.None);
            ChannelCount = await CountActiveChannelsAsync(active, CancellationToken.None);
            PlaylistStatusMessage = error ?? "Lista actualizada.";
        }
        catch (Exception ex)
        {
            PlaylistStatusMessage = "No se pudo refrescar la lista.";
            LogRefreshPlaylistFailed(ex);
        }
        finally
        {
            _playlistRefreshing = false;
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
            TmdbStatusMessage = "No se pudo guardar la clave de TMDB.";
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
            DebugLogStatusMessage = "No se pudo compartir el registro de depuración.";
            LogShareDebugLogFailed(ex);
        }
    }

    // Exporta la configuración a un fichero JSON y lo comparte con
    // el Share del sistema, igual que los registros. El fichero
    // contiene las listas (con posibles credenciales) y la clave
    // de TMDB: la sección avisa de guardarlo en sitio seguro y
    // nunca se registra su contenido.
    [RelayCommand]
    private async Task ExportConfigurationAsync(CancellationToken cancellationToken)
    {
        if (_configurationTransfer is null
            || string.IsNullOrEmpty(_exportedConfigurationFile.FilePath))
        {
            ConfigurationStatusMessage = "Exportar no está disponible.";
            return;
        }

        BeginBusy();
        try
        {
            await Task.Yield();
            string json = await _configurationTransfer.ExportJsonAsync(cancellationToken);
            await _exportedConfigurationFile.SaveAsync(json, cancellationToken);
            _configurationExportedInVisit = true;
            string path = _exportedConfigurationFile.FilePath;
            ConfigurationStatusMessage =
                "Configuración exportada. Guarda el archivo en un sitio seguro: "
                + "contiene tus listas y tu clave de TMDB.";
            await ShareConfigurationFileAsync(path);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ConfigurationStatusMessage = "No se pudo exportar la configuración.";
            LogExportConfigurationFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    // Importa una configuración exportada: selector de fichero,
    // validación y confirmación antes de sustituir la actual. Al
    // terminar se recargan los ajustes, el tema importado se
    // aplica y la lista activa se recarga.
    [RelayCommand]
    private async Task ImportConfigurationAsync(CancellationToken cancellationToken)
    {
        if (_configurationTransfer is null)
        {
            ConfigurationStatusMessage = "Importar no está disponible.";
            return;
        }

        FileResult? picked;
        try
        {
            picked = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Elige tu configuración exportada",
            });
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ConfigurationStatusMessage = "No se pudo abrir el selector de archivos.";
            LogImportConfigurationFailed(ex);
            return;
        }

        if (picked is null)
        {
            return;
        }

        BeginBusy();
        try
        {
            await Task.Yield();
            string? json;
            await using (Stream stream = await picked.OpenReadAsync())
            using (var reader = new StreamReader(stream))
            {
                json = await ReadBoundedAsync(reader, cancellationToken);
            }

            if (json is null)
            {
                ConfigurationStatusMessage =
                    "El archivo no es una configuración válida de AmiIptvPlayer.";
                return;
            }

            Result<AppConfigurationExport> parsed =
                ConfigurationTransferService.Parse(json);
            if (parsed is not { IsSuccess: true, Value: not null })
            {
                ConfigurationStatusMessage = parsed.DomainError?.Message
                    ?? "El archivo no es una configuración válida de AmiIptvPlayer.";
                return;
            }

            bool confirmed = await ConfirmImportAsync(
                "Importar configuración",
                "Se sustituirán tus listas, ajustes, favoritos e historial "
                + "actuales por los del archivo. ¿Seguro que quieres importar?");
            if (!confirmed)
            {
                return;
            }

            Result imported = await _configurationTransfer.ImportAsync(
                parsed.Value,
                cancellationToken);
            if (imported.IsFailure)
            {
                ConfigurationStatusMessage = imported.DomainError?.Message
                    ?? "No se pudo importar la configuración.";
                return;
            }

            if (_themeService is not null
                && parsed.Value.Theme is { } exportedTheme
                && Enum.TryParse(exportedTheme.Preset, ignoreCase: true, out ThemePreset preset))
            {
                await _themeService.ApplyAsync(
                    new ThemeChoice(preset, exportedTheme.CustomHex, exportedTheme.IsDark),
                    cancellationToken);
            }

            _logService.SetEnabled(parsed.Value.Settings.DebugLoggingEnabled);
            ConfigurationStatusMessage = "Configuración importada.";
            await LoadAsync(cancellationToken);
            if (_channelsViewModel is not null)
            {
                await _channelsViewModel.ReloadAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ConfigurationStatusMessage = "No se pudo importar la configuración.";
            LogImportConfigurationFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    // Lee el fichero elegido con tope: sin él, elegir por error un
    // fichero enorme lo cargaría entero en memoria antes de que
    // Parse pudiera rechazarlo. Null si supera el tope.
    private static async Task<string?> ReadBoundedAsync(
        StreamReader reader,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        char[] buffer = new char[8192];
        int read;
        while ((read = await reader.ReadAsync(buffer, cancellationToken)) > 0)
        {
            builder.Append(buffer, 0, read);
            if (builder.Length > ConfigurationTransferService.MaxImportJsonLength)
            {
                return null;
            }
        }

        return builder.ToString();
    }

    [RelayCommand]
    private async Task ClearHistoryAsync(CancellationToken cancellationToken)
    {
        bool confirmed = await ConfirmDeleteAsync(
            "Borrar historial",
            "¿Seguro que quieres borrar el historial de reproducción?");
        if (!confirmed)
        {
            return;
        }

        try
        {
            await _historyStore.ClearAsync(cancellationToken);
            HistoryCount = 0;
            StatusMessage = "Historial borrado.";
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudo borrar el historial.";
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
            StatusMessage = "No se pudo abrir la página de favoritos.";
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
            StatusMessage = "No se pudo abrir la página de listas.";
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
            StatusMessage = "No se pudo abrir la página de temas.";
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

    // Estado de la EPG de la lista activa en Ajustes (pauta 72): su
    // nombre, si hay activa, cuándo se actualizó su guía y si su
    // fuente configurada en «Mis listas» está disponible. Al cambiar
    // de lista activa con Ajustes en pantalla, la sección pasa a
    // mostrar la guía de la nueva. La configuración (modo y URL
    // custom) no se toca aquí.
    private async Task LoadEpgConfigAsync(
        SavedPlaylist? active,
        CancellationToken cancellationToken,
        Func<bool>? isCurrent = null)
    {
        DateTimeOffset? lastUpdated = active is null
            ? null
            : await _epgService.GetLastUpdatedAsync(active, cancellationToken);
        if (isCurrent is not null && !isCurrent())
        {
            // Un refresco más nuevo ya está en marcha: no pisar su
            // sección EPG con los datos de este.
            return;
        }

        _activePlaylist = active;
        HasActivePlaylist = active is not null;
        EpgPlaylistName = active is null ? "Sin lista activa" : $"Lista activa: {active.Name}";
        EpgLastUpdated = lastUpdated is null ? "EPG no cargada." : $"EPG actualizada: {lastUpdated:dd/MM/yyyy HH:mm}.";
        UpdateEpgAvailabilityStatus();
    }

    // Aviso en español cuando la fuente EPG de la lista activa no está
    // disponible: sin lista activa, en modo por defecto sin datos
    // Xtream en su URL, o en custom sin URL escrita. Se apunta a
    // «Mis listas», donde se edita la configuración (pauta 72). Nunca
    // se muestra la URL derivada.
    private void UpdateEpgAvailabilityStatus()
    {
        string? warning = _activePlaylist switch
        {
            null => "EPG no disponible: no hay lista activa. Elige una lista en «Mis listas».",
            { } active when EpgSource.ModeFor(active) == EpgSourceMode.Custom
                && EpgSource.CustomUrlFor(active) is null => EpgErrors.NotConfigured.Message,
            { } active when EpgSource.ModeFor(active) == EpgSourceMode.Default
                && EpgSource.DeriveDefaultUrl(active.Url) is null =>
                "EPG por defecto no disponible: la lista activa no trae usuario y contraseña de Xtream. Usa EPG custom en «Mis listas», editando la lista.",
            _ => null,
        };
        if (warning is null)
        {
            if (_epgAvailabilityWarningShown)
            {
                EpgStatusMessage = null;
                _epgAvailabilityWarningShown = false;
            }

            return;
        }

        EpgStatusMessage = warning;
        _epgAvailabilityWarningShown = true;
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
            _ => StatusMessage = "No se pudo guardar el ajuste.");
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
            _ => StatusMessage = "No se pudo guardar el ajuste.");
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
            _ => StatusMessage = "No se pudo guardar el ajuste.");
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
            _ => StatusMessage = "No se pudo guardar el ajuste.");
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
            _ => StatusMessage = "No se pudo guardar el ajuste.");
    }

    partial void OnPreferredAudioLanguageChanged(TrackLanguageOption value)
    {
        if (_loadingSettings || value is null)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SavePreferredAudioLanguageAsync(value.Code, CancellationToken.None),
            _logger,
            _ => StatusMessage = "No se pudo guardar el ajuste.");
    }

    partial void OnPreferredSubtitleLanguageChanged(TrackLanguageOption value)
    {
        if (_loadingSettings || value is null)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SavePreferredSubtitleLanguageAsync(value.Code, CancellationToken.None),
            _logger,
            _ => StatusMessage = "No se pudo guardar el ajuste.");
    }

    partial void OnAutoPlayOnReturnHomeChanged(bool value)
    {
        if (_loadingSettings)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SaveAutoPlayOnReturnHomeAsync(value, CancellationToken.None),
            _logger,
            _ => StatusMessage = "No se pudo guardar el ajuste.");
    }

    partial void OnAutoPlayNextEpisodeChanged(bool value)
    {
        if (_loadingSettings)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _appSettingsStore.SaveAutoPlayNextEpisodeAsync(value, CancellationToken.None),
            _logger,
            _ => StatusMessage = "No se pudo guardar el ajuste.");
    }

    partial void OnSeekIntervalSecondsChanged(int value)
    {
        if (_loadingSettings || _playerSettingsStore is null)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(
            _playerSettingsStore.SaveSeekIntervalSecondsAsync(value, CancellationToken.None),
            _logger,
            _ => StatusMessage = "No se pudo guardar el ajuste.");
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
            _ => StatusMessage = "No se pudo guardar el ajuste.");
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
            _ => StatusMessage = "No se pudo guardar el ajuste.");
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
            _ => StatusMessage = "No se pudo guardar el ajuste.");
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

    [LoggerMessage(EventId = 12, Level = LogLevel.Error, Message = "Failed to export the configuration.")]
    private partial void LogExportConfigurationFailed(Exception exception);

    [LoggerMessage(EventId = 13, Level = LogLevel.Error, Message = "Failed to import the configuration.")]
    private partial void LogImportConfigurationFailed(Exception exception);

    [LoggerMessage(EventId = 14, Level = LogLevel.Warning, Message = "Failed to delete the exported configuration file from the cache.")]
    private partial void LogDeleteExportedConfigurationFailed(Exception exception);

}
