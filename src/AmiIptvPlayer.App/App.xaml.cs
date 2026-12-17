using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views;
using AmiIptvPlayer.Application.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Maui.Storage;

namespace AmiIptvPlayer.App;

public sealed partial class App : Microsoft.Maui.Controls.Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    // Arranque (pauta 39): la ventana abre con la pantalla de inicio,
    // que cubre todo mientras carga la lista y la EPG; cuando termina
    // (o el usuario pulsa «Continuar a la app» tras un error o sin
    // lista), se sustituye por AppShell. AppShell se crea directamente
    // con `new`: NO se resuelve desde DI, porque no está registrada y
    // `GetRequiredService<AppShell>()` lanza InvalidOperationException
    // («No service for type ... has been registered») y la app se cierra
    // al arrancar (pauta 46): pasaba tanto al darle a «Continuar» tras
    // un error o sin lista como al terminar bien la carga, porque en los
    // dos casos se llega aquí. Si el proveedor de servicios no está
    // disponible al crear la ventana, se abre AppShell directamente y
    // la app funciona igual, sin pantalla de arranque.
    protected override Window CreateWindow(IActivationState? activationState)
    {
        IServiceProvider? services = activationState?.Context as IServiceProvider
            ?? Handler?.MauiContext?.Services;
        if (services is null)
        {
            _window = new Window(new AppShell());
            return _window;
        }

        var startupPage = new StartupPage(
            StartupViewModel.Create(services, AppInfo.VersionString),
            services.GetRequiredService<ILogger<StartupPage>>());
        startupPage.StartupCompleted += OnStartupCompleted;
        _window = new Window(startupPage);
        SyncDebugLogging(services);
        DeleteExportedConfiguration(services);
        return _window;
    }

    // El JSON de configuración exportado contiene credenciales y no
    // debe quedarse en la caché privada tras compartirlo: al
    // arrancar se borra el que quede de una exportación anterior
    // (decisión de David del 2026-12-16, OQ-2 de la revisión de la
    // PR #5; también se borra al abrir Ajustes). Best-effort: un
    // fallo no impide arrancar ni enseña error.
    private static void DeleteExportedConfiguration(IServiceProvider services)
    {
        ILogger<App> logger = services.GetService<ILogger<App>>()
            ?? NullLogger<App>.Instance;
        try
        {
            if (services.GetService<IExportedConfigurationFileStore>() is { } exportedConfiguration)
            {
                _ = SafeFireAndForget.RunAsync(
                    exportedConfiguration.DeleteAsync(CancellationToken.None),
                    logger);
            }
        }
        catch (Exception ex)
        {
            // Best-effort de verdad: ni resolver el almacén ni una
            // excepción síncrona del borrado pueden cerrar la app al
            // arrancar; se reintentará al abrir Ajustes.
            LogDeleteExportedConfigurationFailed(logger, ex);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Failed to delete the exported configuration file from the cache at startup.")]
    private static partial void LogDeleteExportedConfigurationFailed(ILogger logger, Exception exception);

    // Registros de depuración (pauta 47): el interruptor de Ajustes se
    // lee aquí, al arrancar, para que el servicio escriba desde el
    // primer paso del arranque; Ajustes lo vuelve a sincronizar al
    // cargar y al cambiar el interruptor.
    private static void SyncDebugLogging(IServiceProvider services)
    {
        if (services.GetService<ILogService>() is { } logService)
        {
            logService.SetEnabled(Preferences.Get(
                PreferenceAppSettingsStore.DebugLoggingEnabledKey,
                IAppSettingsStore.DefaultDebugLoggingEnabled));
        }
    }

    private void OnStartupCompleted(object? sender, EventArgs e)
    {
        if (_window is null)
        {
            return;
        }

        _window.Page = new AppShell();
    }

    // Al salir de la app se hace stop del reproductor: ningún canal sigue
    // sonando en segundo plano. El canal se conserva en el coordinador
    // para reanudarlo al volver a una vista con reproductor.
    protected override void OnSleep()
    {
        base.OnSleep();
        PlaybackCoordinatorOrNull()?.StopAll();
    }

    // Al volver a la app, si la vista visible tiene reproductor se reanuda
    // lo que estaba sonando; en una vista sin reproductor no se reanuda
    // nada. Es el respaldo del OnAppearing de cada página por si este no
    // se vuelve a disparar al regresar del fondo.
    protected override void OnResume()
    {
        base.OnResume();
        if (PlaybackCoordinatorOrNull() is null)
        {
            return;
        }

        if (Shell.Current?.CurrentPage is PlayerPage { BindingContext: PlayerViewModel playerViewModel })
        {
            playerViewModel.ResumeFullscreen();
        }
        else if (Shell.Current?.CurrentPage is HomePage { BindingContext: ChannelsViewModel channelsViewModel })
        {
            channelsViewModel.ResumeInline();
        }
    }

    private IPlaybackCoordinator? PlaybackCoordinatorOrNull() =>
        Handler?.MauiContext?.Services.GetService<IPlaybackCoordinator>();
}
