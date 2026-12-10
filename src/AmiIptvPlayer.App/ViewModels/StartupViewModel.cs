using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// Pantalla de inicio / splash al arrancar la app (pauta 39): cubre todo
// mientras carga la lista y la EPG, con los pasos visibles que se van
// marcando según avanza la carga real: «Inicializando», «Cargando lista»
// y «Cargando EPG». La carga real es la de ChannelsViewModel
// (InitializeAsync): descarga y parsea la lista una sola vez y, dentro,
// enriquece con la EPG (desde la caché o desde el url-tvg de la lista).
// Este ViewModel no duplica esa lógica: solo la dispara, comprueba
// después si quedó una guía EPG disponible y avisa cuando la app está
// lista para mostrarse. La EPG nunca bloquea el arranque: sin guía, la
// app abre igual y lo indica. Si no hay lista guardada o la carga falla,
// no se queda bloqueado: muestra el error y un botón para continuar a
// la app. La navegación (mostrar AppShell) la hace quien escucha
// LoadCompleted; este ViewModel no conoce la Shell ni las páginas.
public sealed partial class StartupViewModel : ObservableObject
{
    // Texto que se muestra si la carga de la lista falla: sin detalle
    // técnico (ese solo va a los logs), con la salida para continuar.
    public const string PlaylistLoadErrorMessage =
        "No se pudo cargar la lista. Puedes continuar a la app y probar de nuevo en Ajustes.";

    // Texto que se muestra si el arranque falla de forma inesperada.
    public const string UnexpectedErrorMessage =
        "La app no se pudo iniciar. Puedes continuar a la app y probar de nuevo.";

    private readonly ChannelsViewModel _channelsViewModel;
    private readonly IPlaylistStore _playlistStore;
    private readonly IEpgService _epgService;
    private readonly ILogger<StartupViewModel> _logger;
    private readonly ILogService _logService;
    private bool _started;

    public StartupViewModel(
        ChannelsViewModel channelsViewModel,
        IPlaylistStore playlistStore,
        IEpgService epgService,
        ILogger<StartupViewModel> logger,
        string appVersion,
        ILogService logService)
    {
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(playlistStore);
        ArgumentNullException.ThrowIfNull(epgService);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentException.ThrowIfNullOrWhiteSpace(appVersion);
        ArgumentNullException.ThrowIfNull(logService);
        _channelsViewModel = channelsViewModel;
        _playlistStore = playlistStore;
        _epgService = epgService;
        _logger = logger;
        _logService = logService;
        AppVersion = appVersion;
    }

    // Versión que se muestra al pie de la pantalla de arranque.
    public string AppVersion { get; }

    // Paso actual, en texto, para la pantalla de arranque.
    [ObservableProperty]
    private string _currentStepText = "Inicializando…";

    [ObservableProperty]
    private bool _isInitializingActive;

    [ObservableProperty]
    private bool _isInitializingDone;

    [ObservableProperty]
    private bool _isPlaylistActive;

    [ObservableProperty]
    private bool _isPlaylistDone;

    [ObservableProperty]
    private bool _isEpgActive;

    [ObservableProperty]
    private bool _isEpgDone;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private bool _hasNoPlaylist;

    // True cuando quedó una guía EPG disponible tras la carga (en caché
    // o cargada con la lista). Sin EPG la app abre igual; solo se indica.
    [ObservableProperty]
    private bool _hasEpg;

    // Nota «Sin EPG» al terminar sin guía: la app funciona sin ella y
    // se configura en Ajustes. Solo cuando el arranque fue bien.
    [ObservableProperty]
    private bool _showNoEpgNote;

    // La pantalla de arranque está lista para dejar paso a la app: la
    // carga terminó bien, o hay un error o no hay lista y el usuario
    // puede continuar igualmente. La escucha App para mostrar AppShell.
    public event EventHandler? LoadCompleted;

    // Se puede continuar a la app aunque el arranque no fuera bien: con
    // error de carga o sin lista guardada. Solo entonces se ve el botón.
    public bool CanContinue => HasError || HasNoPlaylist;

    // Crea el ViewModel desde el proveedor de servicios de la app, sin
    // registrarlo en MauiProgram: lo usan App y StartupPage. Usa solo
    // IServiceProvider.GetService (BCL): este archivo también se compila
    // en el proyecto de tests, donde el paquete de DI no está referenciado.
    public static StartupViewModel Create(IServiceProvider services, string appVersion)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new StartupViewModel(
            RequiredService<ChannelsViewModel>(services),
            RequiredService<IPlaylistStore>(services),
            RequiredService<IEpgService>(services),
            RequiredService<ILogger<StartupViewModel>>(services),
            appVersion,
            RequiredService<ILogService>(services));
    }

    private static T RequiredService<T>(IServiceProvider services)
        where T : class =>
        services.GetService(typeof(T)) is T service
            ? service
            : throw new InvalidOperationException($"Required service {typeof(T).FullName} is not registered.");

    // Arranque real, en tres pasos visibles. Idempotente: un segundo
    // OnAppearing no vuelve a cargar nada.
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        IsBusy = true;
        _logService.LogInfo("Arranque", "Inicio del arranque.");
        try
        {
            // Paso 1 «Inicializando»: comprobar si hay lista guardada.
            CurrentStepText = "Inicializando…";
            IsInitializingActive = true;
            await Task.Yield();
            SavedPlaylist? active = await _playlistStore.GetActiveAsync(cancellationToken);
            IsInitializingActive = false;
            IsInitializingDone = true;
            if (active is null)
            {
                CurrentStepText = "Sin lista guardada";
                MarkRemainingStepsDone();
                HasNoPlaylist = true;
                IsBusy = false;
                _logService.LogInfo("Arranque", "Sin lista guardada.");
                return;
            }

            // Paso 2 «Cargando lista»: la carga real (lista + EPG) es la
            // de ChannelsViewModel, que ya la tiene cacheada en memoria
            // para el resto de la sesión; aquí no se descarga nada dos
            // veces.
            CurrentStepText = "Cargando lista…";
            IsPlaylistActive = true;
            await Task.Yield();
            await _channelsViewModel.InitializeAsync(cancellationToken);
            IsPlaylistActive = false;
            IsPlaylistDone = true;
            if (!string.IsNullOrWhiteSpace(_channelsViewModel.ErrorMessage))
            {
                CurrentStepText = "No se pudo cargar la lista";
                MarkRemainingStepsDone();
                ErrorMessage = PlaylistLoadErrorMessage;
                HasError = true;
                IsBusy = false;
                _logService.LogWarning("Arranque", $"No se pudo cargar la lista: {_channelsViewModel.ErrorMessage}");
                return;
            }

            // Paso 3 «Cargando EPG»: la guía se cargó dentro del paso
            // anterior (o ya estaba en caché); aquí se comprueba si
            // quedó disponible. Sin guía no es un error: la app abre
            // igual y lo indica. Si la comprobación misma falla, tampoco
            // bloquea el arranque: se sigue sin EPG.
            CurrentStepText = "Cargando EPG…";
            IsEpgActive = true;
            await Task.Yield();
            HasEpg = await HasCachedGuideAsync(cancellationToken);
            IsEpgActive = false;
            IsEpgDone = true;
            ShowNoEpgNote = !HasEpg;

            CurrentStepText = "Listo";
            IsBusy = false;
            _logService.LogInfo("Arranque", HasEpg ? "Arranque completado: con EPG." : "Arranque completado: sin EPG.");
            LoadCompleted?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogStartupFailed(ex);
            CurrentStepText = "No se pudo iniciar la app";
            MarkRemainingStepsDone();
            ErrorMessage = UnexpectedErrorMessage;
            HasError = true;
            IsBusy = false;
            _logService.LogError("Arranque", "El arranque falló.", ex);
        }
    }

    // El botón «Continuar a la app» de la pantalla de arranque: solo
    // tiene sentido cuando el arranque no fue bien (error o sin lista);
    // si la carga fue bien, LoadCompleted ya se lanzó solo.
    [RelayCommand]
    private void Continue()
    {
        if (!CanContinue)
        {
            return;
        }

        _logService.LogInfo("Arranque", "Continuar a la app pulsado.");
        LoadCompleted?.Invoke(this, EventArgs.Empty);
    }

    // Los pasos que quedan se marcan como terminados cuando el arranque
    // se detiene antes de tiempo (sin lista o con error): no queda nada
    // pendiente por cargar.
    private void MarkRemainingStepsDone()
    {
        IsInitializingActive = false;
        IsInitializingDone = true;
        IsPlaylistActive = false;
        IsPlaylistDone = true;
        IsEpgActive = false;
        IsEpgDone = true;
    }

    // Lectura barata de la guía en caché: solo dice si hay EPG
    // disponible. Nunca lanza: si la lectura falla, se sigue sin EPG.
    private async Task<bool> HasCachedGuideAsync(CancellationToken cancellationToken)
    {
        try
        {
            EpgGuide? guide = await _epgService.GetCachedGuideAsync(cancellationToken);
            return guide is not null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogEpgCheckFailed(ex);
            return false;
        }
    }

    partial void OnHasErrorChanged(bool value) => OnPropertyChanged(nameof(CanContinue));

    partial void OnHasNoPlaylistChanged(bool value) => OnPropertyChanged(nameof(CanContinue));

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Startup failed.")]
    private partial void LogStartupFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Could not check whether an EPG guide is cached; starting without EPG.")]
    private partial void LogEpgCheckFailed(Exception exception);
}
