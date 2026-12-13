using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views.Controls;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

public sealed partial class HomePage : ContentPage
{
    private readonly ChannelsViewModel _viewModel;
    private readonly ILogger<HomePage> _logger;
    private bool _landscape;

    public HomePage(ChannelsViewModel viewModel, ILogger<HomePage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _logger = logger;
        BindingContext = viewModel;
        // El reproductor en línea aún no escuchaba MediaFailed (hueco
        // conocido, pauta 37): un fallo del stream en Inicio no llegaba
        // a la UI y el usuario no veía por qué no sonaba nada. Se
        // escucha por el mismo camino que el de pantalla completa: el
        // mismo mensaje en español y la misma limpieza al abrir bien.
        InlinePlayer.MediaFailed += OnInlineMediaFailed;
        InlinePlayer.MediaOpened += OnInlineMediaOpened;
        // Pauta 55: los botones play/pausa de los controles nativos
        // actúan sobre el ExoPlayer sin pasar por el coordinador; este
        // evento sincroniza el estado único con el reproductor real,
        // para que la pausa pare el audio y el play no duplique la
        // reproducción.
        InlinePlayer.PlayWhenReadyChanged += OnInlinePlayWhenReadyChanged;
    }

    // El stream en línea no se pudo cargar o decodificar: mismo mensaje
    // en español que en el reproductor a pantalla completa y el error
    // apuntado en «Notificaciones» (pauta 73). El detalle técnico solo
    // va a logs.
    private void OnInlineMediaFailed(object? sender, ExoPlayerMediaFailedEventArgs e)
    {
        _viewModel.ReportInlinePlaybackFailure();
        LogInlinePlaybackFailed(e.ErrorMessage ?? "Unknown playback failure.");
    }

    // El stream en línea abrió bien: se limpia cualquier error anterior
    // para que no se quede fijo en pantalla (pauta 37).
    private void OnInlineMediaOpened(object? sender, EventArgs e) => _viewModel.ErrorMessage = null;

    private void OnInlinePlayWhenReadyChanged(object? sender, ExoPlayerPlayWhenReadyChangedEventArgs e) =>
        _viewModel.ReportInlineNativePlaybackState(e.PlayWhenReady);

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Al volver a Inicio se reanuda el canal que estaba sonando (si lo
        // había); la pausa al salir está en OnDisappearing.
        // ResumeInline reanuda si estaba en pausa; si el coordinador ya
        // decía que sonaba pero el nativo estaba parado (desincronía),
        // InlineIsPlaying lo reafirma con Play() igualmente (pauta 55).
        if (_viewModel.ResumeInline() || _viewModel.InlineIsPlaying)
        {
            InlinePlayer.Play();
        }

        _ = SafeFireAndForget.RunAsync(_viewModel.EnterHomeTabAsync(), _logger);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        InlinePlayer.Pause();
        _viewModel.PauseInline();
    }

    // En horizontal el reproductor va a la izquierda y el contenido a la
    // derecha; en vertical todo apilado. Los grupos se ven 3 a la vez en
    // horizontal porque el panel derecho es estrecho y la fila tiene scroll.
    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        bool landscape = width > height;
        if (landscape == _landscape)
        {
            return;
        }

        _landscape = landscape;
        if (landscape)
        {
            RootGrid.ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)];
            RootGrid.RowDefinitions = [new RowDefinition(GridLength.Star)];
            Grid.SetRow(PlayerArea, 0);
            Grid.SetColumn(PlayerArea, 0);
            Grid.SetRow(ContentScroll, 0);
            Grid.SetColumn(ContentScroll, 1);
            Grid.SetRow(LoadingIndicator, 0);
            Grid.SetColumn(LoadingIndicator, 1);
            PlayerArea.HeightRequest = -1;
        }
        else
        {
            RootGrid.ColumnDefinitions = [new ColumnDefinition(GridLength.Star)];
            RootGrid.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)];
            Grid.SetRow(PlayerArea, 0);
            Grid.SetColumn(PlayerArea, 0);
            Grid.SetRow(ContentScroll, 2);
            Grid.SetColumn(ContentScroll, 0);
            Grid.SetRow(LoadingIndicator, 1);
            Grid.SetColumn(LoadingIndicator, 0);
            PlayerArea.HeightRequest = 220;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Inline playback failed: {Reason}")]
    private partial void LogInlinePlaybackFailed(string reason);
}
