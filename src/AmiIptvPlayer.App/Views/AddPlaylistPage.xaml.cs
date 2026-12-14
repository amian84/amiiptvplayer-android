using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class AddPlaylistPage : ContentPage
{
    private readonly AddPlaylistViewModel _viewModel;
    private readonly ILogger<AddPlaylistPage> _logger;

    public AddPlaylistPage(AddPlaylistViewModel viewModel, ILogger<AddPlaylistPage> logger)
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
            _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null),
            _logger,
            _ => _viewModel.StatusMessage = "No se pudieron cargar las listas guardadas.");
    }
}
