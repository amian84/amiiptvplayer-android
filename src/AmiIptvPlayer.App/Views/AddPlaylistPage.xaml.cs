using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Views;

public partial class AddPlaylistPage : ContentPage
{
    private readonly AddPlaylistViewModel _viewModel;

    public AddPlaylistPage(AddPlaylistViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = _viewModel.LoadSavedPlaylistsCommand.ExecuteAsync(null);
    }
}
