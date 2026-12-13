using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class SettingsPage : ContentPage
{
    private readonly SettingsViewModel _viewModel;
    private readonly ILogger<SettingsPage> _logger;

    public SettingsPage(SettingsViewModel viewModel, ILogger<SettingsPage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = SafeFireAndForget.RunAsync(
            _viewModel.LoadCommand.ExecuteAsync(null),
            _logger,
            _ => _viewModel.StatusMessage = "No se pudieron cargar los ajustes.");
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        // El ViewModel es transitorio y escucha al singleton de
        // canales para refrescar los contadores (pauta 66): al salir
        // de Ajustes se desuscribe, y al volver LoadAsync lo
        // resuscribe.
        _viewModel.DetachFromChannels();
    }
}
