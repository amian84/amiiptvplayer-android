using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Views.Controls;

// Panel lateral del reproductor (pauta 51): todo son bindings al
// PlayerSidebarViewModel; la flechita y la animación de apertura
// las pone PlayerPage. Aquí solo el scroll: posicionar en la
// fila de lo que suena al abrir y pedir la ventana anterior al
// acercarse al principio de la cargada.
public sealed partial class PlayerSidebarView : ContentView
{
    public PlayerSidebarView()
    {
        InitializeComponent();
    }

    public void ScrollToCurrent()
    {
        if (BindingContext is PlayerSidebarViewModel viewModel
            && viewModel.CurrentRow is { } current)
        {
            RowsList.ScrollTo(current, position: ScrollToPosition.Center, animate: false);
        }
    }

    private void OnRowsScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        if (e.FirstVisibleItemIndex <= 5
            && BindingContext is PlayerSidebarViewModel viewModel
            && viewModel.LoadPreviousCommand.CanExecute(null))
        {
            viewModel.LoadPreviousCommand.Execute(null);
        }
    }
}
