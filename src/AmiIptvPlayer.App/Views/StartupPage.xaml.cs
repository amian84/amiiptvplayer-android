using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

// Pantalla de inicio / splash al arrancar la app (pauta 39). Es la
// primera página de la ventana; cuando el ViewModel termina la carga
// (o el usuario pulsa «Continuar a la app» tras un error o sin lista),
// avisa con StartupCompleted y App la sustituye por AppShell.
public sealed partial class StartupPage : ContentPage
{
    private readonly StartupViewModel _viewModel;
    private readonly ILogger<StartupPage> _logger;

    public StartupPage(StartupViewModel viewModel, ILogger<StartupPage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        BindingContext = viewModel;
        _viewModel.LoadCompleted += OnLoadCompleted;
    }

    // Se lanza cuando la carga termina (o el usuario decide continuar):
    // App muestra entonces AppShell.
    public event EventHandler? StartupCompleted;

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = SafeFireAndForget.RunAsync(_viewModel.StartAsync(), _logger);
    }

    private void OnLoadCompleted(object? sender, EventArgs e) => StartupCompleted?.Invoke(this, e);
}
