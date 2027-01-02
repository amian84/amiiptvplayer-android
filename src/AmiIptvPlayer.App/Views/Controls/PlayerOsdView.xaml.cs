using System.ComponentModel;
using AmiIptvPlayer.App.ViewModels;

namespace AmiIptvPlayer.App.Views.Controls;

// OSD propio (pauta 51): la vista conecta el arrastre de la
// barra de progreso y la forma de la hoja de pistas (pauta 82)
// con el ViewModel; el resto son bindings.
public sealed partial class PlayerOsdView : ContentView
{
    // Pauta 82: en el reproductor pequeño de Inicio la lista de
    // pistas es una hoja inferior a todo el ancho, sobre la
    // barra de controles y con tres filas visibles (el vídeo
    // mide 220 de alto: sobre la barra solo cabía una fila, que
    // era la queja de David); a pantalla completa va a la
    // derecha con ancho máximo, sobre la barra sin taparla y
    // con cinco filas.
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

    private PlayerOsdViewModel? _viewModel;

    private static void OnIsCompactChanged(
        BindableObject bindable,
        object oldValue,
        object newValue)
    {
        if (bindable is PlayerOsdView view)
        {
            view.ApplyCompact();
        }
    }

    // La forma de la hoja depende de IsCompact y el tope de
    // filas vive en el ViewModel, que puede llegar después de
    // IsCompact (en HomePage.xaml va antes que BindingContext):
    // se aplica al cambiar cualquiera de los dos.
    private void ApplyCompact()
    {
        TrackSheet.HorizontalOptions = IsCompact
            ? LayoutOptions.Fill
            : LayoutOptions.End;
        TrackSheet.WidthRequest = IsCompact ? -1 : 320;
        // En línea la hoja tapa la barra de controles mientras
        // está abierta (se cierra al elegir pista); a pantalla
        // completa queda por encima de ella, sin tapar los
        // iconos que la abren y la cierran.
        TrackSheet.Margin = IsCompact
            ? new Thickness(12)
            : new Thickness(12, 12, 12, 100);
        ViewModel?.SetMaxVisibleTrackRows(IsCompact ? 3 : 5);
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
        // Sin desuscribir el anterior, un ViewModel viejo podría
        // seguir cambiando InputTransparent de esta vista.
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = ViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            InputTransparent = !_viewModel.IsVisible;
        }

        ApplyCompact();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        if (e.PropertyName == nameof(PlayerOsdViewModel.IsVisible))
        {
            InputTransparent = !viewModel.IsVisible;
        }
        else if (e.PropertyName == nameof(PlayerOsdViewModel.IsSeekFeedbackVisible)
            && viewModel.IsSeekFeedbackVisible)
        {
            // Aparece de golpe y se desvanece; el ViewModel lo
            // oculta al vencer su temporizador.
            Border feedback = viewModel.SeekFeedbackOnRight
                ? SeekFeedbackRight
                : SeekFeedbackLeft;
            feedback.Opacity = 1;
            _ = feedback.FadeToAsync(0, 700, Easing.CubicOut);
        }
    }

    private PlayerOsdViewModel? ViewModel => BindingContext as PlayerOsdViewModel;

    private void OnSeekDragStarted(object? sender, EventArgs e) => ViewModel?.BeginSeek();

    private void OnSeekDragCompleted(object? sender, EventArgs e) =>
        ViewModel?.EndSeek(SeekSlider.Value);
}
