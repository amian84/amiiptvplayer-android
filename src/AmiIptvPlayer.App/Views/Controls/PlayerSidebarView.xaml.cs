using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Views.Controls;

// Panel lateral del reproductor (pauta 51): todo son bindings al
// PlayerSidebarViewModel; la flechita y la animación de apertura
// las pone PlayerPage. Aquí solo el scroll: posicionar en la
// fila de lo que suena al abrir y pedir la ventana anterior
// solo cuando el usuario hace scroll hacia arriba de verdad:
// el evento de scroll también salta al posicionar y al
// anteponer filas, y sin este cuidado la carga anterior se
// redisparaba sola hasta llegar al principio de la lista,
// viéndose incrementar sin quedar en lo que suena (prueba en
// el móvil del 2027-01-01).
public sealed partial class PlayerSidebarView : ContentView
{
    private readonly TimeProvider _timeProvider = TimeProvider.System;
    private bool _loadingPrevious;
    private DateTimeOffset _suppressLoadPreviousUntil;

    public PlayerSidebarView()
    {
        InitializeComponent();
    }

    private void OnRowImageBindingContextChanged(object? sender, EventArgs e)
    {
        if (sender is Image image)
        {
            image.Source = null;
            if (image.BindingContext is PlayerSidebarRowViewModel row
                && !string.IsNullOrWhiteSpace(row.LogoUrl))
            {
                image.Source = row.LogoUrl;
            }
        }
    }

    public void ScrollToCurrent()
    {
        _suppressLoadPreviousUntil = _timeProvider.GetUtcNow().AddSeconds(1);
        ScrollToCurrentIndex();
        // Reintentos tras la animación y la primera medida de
        // la lista: el primer scroll puede caer antes de que
        // la CollectionView tenga tamaño o filas realizadas.
        Dispatcher.DispatchDelayed(
            TimeSpan.FromMilliseconds(150),
            ScrollToCurrentIndex);
        Dispatcher.DispatchDelayed(
            TimeSpan.FromMilliseconds(450),
            ScrollToCurrentIndex);
    }

    private void ScrollToCurrentIndex()
    {
        if (BindingContext is PlayerSidebarViewModel viewModel
            && viewModel.CurrentRowIndex >= 0)
        {
            _suppressLoadPreviousUntil = _timeProvider.GetUtcNow().AddSeconds(1);
            RowsList.ScrollTo(
                viewModel.CurrentRowIndex,
                position: ScrollToPosition.Center,
                animate: false);
        }
    }

    private void OnRowsScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        if (_loadingPrevious
            || _timeProvider.GetUtcNow() < _suppressLoadPreviousUntil
            || e.VerticalDelta >= 0
            || e.FirstVisibleItemIndex > 5
            || BindingContext is not PlayerSidebarViewModel viewModel
            || viewModel.Rows.Count == 0
            || !viewModel.LoadPreviousCommand.CanExecute(null))
        {
            return;
        }

        _ = LoadPreviousKeepingAnchorAsync(viewModel);
    }

    // Tras anteponer la ventana anterior, se vuelve a la fila
    // que estaba arriba para que la lista no salte ni vuelva a
    // pedir otra ventana sin que el usuario siga subiendo.
    private async Task LoadPreviousKeepingAnchorAsync(PlayerSidebarViewModel viewModel)
    {
        _loadingPrevious = true;
        try
        {
            PlayerSidebarRowViewModel anchor = viewModel.Rows[0];
            await viewModel.LoadPreviousCommand.ExecuteAsync(null);
            _suppressLoadPreviousUntil = _timeProvider.GetUtcNow().AddSeconds(1);
            RowsList.ScrollTo(anchor, position: ScrollToPosition.Start, animate: false);
        }
        finally
        {
            _loadingPrevious = false;
        }
    }
}
