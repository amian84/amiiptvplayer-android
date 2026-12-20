using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class ChangelogPage : ContentPage
{
    private readonly ChangelogViewModel _viewModel;
    private readonly ILogger<ChangelogPage> _logger;

    public ChangelogPage(ChangelogViewModel viewModel, ILogger<ChangelogPage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        BindingContext = viewModel;
    }

    // Al abrir «Novedades» quedan leídas y el puntito rojo del
    // menú se apaga hasta la siguiente versión nueva.
    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = SafeFireAndForget.RunAsync(_viewModel.MarkReadAsync(), _logger);
    }
}
