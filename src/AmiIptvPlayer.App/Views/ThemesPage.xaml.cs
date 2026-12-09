using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Views;

public partial class ThemesPage : ContentPage
{
    private readonly ThemesViewModel _viewModel;

    public ThemesPage(ThemesViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = _viewModel.LoadCommand.ExecuteAsync(null);
    }
}
