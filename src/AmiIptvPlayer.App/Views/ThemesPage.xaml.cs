using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class ThemesPage : ContentPage
{
    private readonly ThemesViewModel _viewModel;
    private readonly ILogger<ThemesPage> _logger;

    public ThemesPage(ThemesViewModel viewModel, ILogger<ThemesPage> logger)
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
        _viewModel.IsBusy = true;
        _ = SafeFireAndForget.RunAsync(
            _viewModel.LoadCommand.ExecuteAsync(null),
            _logger,
            _ => _viewModel.ErrorMessage = "No se pudo cargar el tema.");
    }
}
