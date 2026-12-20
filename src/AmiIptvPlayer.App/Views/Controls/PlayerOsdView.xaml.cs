using System.ComponentModel;
using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Views.Controls;

// OSD propio (pauta 51): la vista solo conecta el arrastre de la
// barra de progreso con el ViewModel; el resto son bindings.
public sealed partial class PlayerOsdView : ContentView
{
    // Pauta 82: en el reproductor pequeño de Inicio la lista de
    // pistas es una hoja inferior a todo el ancho; a pantalla
    // completa va a la derecha con ancho máximo.
    public static readonly BindableProperty IsCompactProperty = BindableProperty.Create(
        nameof(IsCompact),
        typeof(bool),
        typeof(PlayerOsdView),
        defaultValue: false,
        propertyChanged: OnIsCompactChanged);

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    private static void OnIsCompactChanged(
        BindableObject bindable,
        object oldValue,
        object newValue)
    {
        if (bindable is PlayerOsdView view && newValue is bool isCompact)
        {
            view.TrackSheet.HorizontalOptions = isCompact
                ? LayoutOptions.Fill
                : LayoutOptions.End;
            view.TrackSheet.WidthRequest = isCompact ? -1 : 320;
        }
    }

    public PlayerOsdView()
    {
        InitializeComponent();
        SeekSlider.DragStarted += OnSeekDragStarted;
        SeekSlider.DragCompleted += OnSeekDragCompleted;
        BindingContextChanged += OnBindingContextChanged;
        // Oculto, el OSD no debe robar el toque que lo enseña: la
        // capa de toque del vídeo va debajo de esta vista.
        InputTransparent = true;
    }

    private void OnBindingContextChanged(object? sender, EventArgs e)
    {
        if (ViewModel is { } viewModel)
        {
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            InputTransparent = !viewModel.IsVisible;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerOsdViewModel.IsVisible) && ViewModel is { } viewModel)
        {
            InputTransparent = !viewModel.IsVisible;
        }
    }

    private PlayerOsdViewModel? ViewModel => BindingContext as PlayerOsdViewModel;

    private void OnSeekDragStarted(object? sender, EventArgs e) => ViewModel?.BeginSeek();

    private void OnSeekDragCompleted(object? sender, EventArgs e) =>
        ViewModel?.EndSeek(SeekSlider.Value);
}
