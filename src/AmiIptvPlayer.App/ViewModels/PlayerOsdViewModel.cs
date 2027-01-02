using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.ApplicationModel;

namespace AmiIptvPlayer.App.ViewModels;

// Estado del OSD propio del reproductor (pauta 51), sustituyendo
// a los controles de serie de ExoPlayer (UseController
// desactivado): play/pausa, stop, directo con «EN VIVO» o VOD con
// barra de progreso y tiempos, iconos separados de audio y
// subtítulos (pauta 82), botón de pantalla completa y
// «Siguiente capítulo» en los últimos 10 s de un episodio. No reproduce nada por sí
// mismo: avisa por eventos y el ViewModel dueño (Inicio o
// pantalla completa) actúa sobre el coordinador único. El mismo
// OSD sirve en línea y a pantalla completa; la barra lateral es
// solo de pantalla completa y vive fuera (PlayerSidebarViewModel),
// con su flechita en el borde izquierdo que la página superpone.
public sealed partial class PlayerOsdViewModel : ObservableObject
{
    // El OSD se oculta solo tras unos segundos sonando, como
    // cualquier reproductor; en pausa o con una lista de pistas abierta se
    // queda. Tocar el vídeo lo enseña de nuevo.
    private static readonly TimeSpan AutoHideDelay = TimeSpan.FromSeconds(4);

    // Ventana del botón «Siguiente capítulo» (pauta 51).
    public static readonly TimeSpan NextEpisodeWindow = TimeSpan.FromSeconds(10);

    // Alto de cada fila de pista; la plantilla de la lista lo
    // usa tal cual para que la altura calculada case con las
    // filas que se ven.
    public const double TrackRowHeight = 44d;

    private readonly TimeProvider _timeProvider;

    // Cómo llevar el auto-hide al hilo de UI: el temporizador
    // vence en un hilo del pool y tocar IsVisible (binding) desde
    // ahí no es seguro. Por defecto se usa MainThread de MAUI;
    // los tests pueden inyectar un despachador síncrono, y si
    // MainThread no existe en el host (tests sin plataforma) se
    // aplica directamente en vez de reventar.
    private readonly Action<Action> _uiDispatcher;
    private ITimer? _autoHideTimer;
    private ITimer? _seekFeedbackTimer;
    private int _seekFeedbackGeneration;

    // Generación del auto-hide: cada rearme la avanza, así un
    // callback ya en vuelo de un temporizador anterior no oculta
    // el OSD tras una interacción posterior.
    private int _autoHideGeneration;
    private bool _seeking;
    private bool _applyingTracks;

    // Identidad (número de entrada) de lo seleccionado: el título
    // puede repetirse entre episodios distintos, así que el
    // cambio de contenido se detecta por número, no por título.
    private int? _selectionEntryNumber;

    public PlayerOsdViewModel(
        TimeProvider? timeProvider = null,
        Action<Action>? uiDispatcher = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _uiDispatcher = uiDispatcher ?? DispatchToMainThread;
    }

    private static void DispatchToMainThread(Action action)
    {
        try
        {
            if (MainThread.IsMainThread)
            {
                action();
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(action);
            }
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException
            or NotImplementedException)
        {
            // Sin plataforma MAUI (host de tests) MainThread puede
            // no existir: se aplica en el hilo actual, que es lo
            // que hacía el temporizador antes.
            action();
        }
    }

    public event EventHandler? PlayPauseRequested;

    public event EventHandler? StopRequested;

    public event EventHandler? FullscreenRequested;

    public event EventHandler? NextEpisodeRequested;

    public event EventHandler<TimeSpan>? SeekRequested;

    public event EventHandler<PlayerTrackOption>? AudioTrackSelected;

    public event EventHandler<PlayerTrackOption>? SubtitleTrackSelected;

    [ObservableProperty]
    private bool _isVisible;

    // Símbolo de avance/retroceso del doble toque (petición de
    // David del 2027-01-01): «▶▶ 10 s» a la derecha o
    // «◀◀ 10 s» a la izquierda, con el intervalo de Ajustes,
    // un momento y se desvanece.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSeekFeedbackRight))]
    [NotifyPropertyChangedFor(nameof(ShowSeekFeedbackLeft))]
    private bool _isSeekFeedbackVisible;

    [ObservableProperty]
    private string? _seekFeedbackText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSeekFeedbackRight))]
    [NotifyPropertyChangedFor(nameof(ShowSeekFeedbackLeft))]
    private bool _seekFeedbackOnRight;

    public bool ShowSeekFeedbackRight => IsSeekFeedbackVisible && SeekFeedbackOnRight;

    public bool ShowSeekFeedbackLeft => IsSeekFeedbackVisible && !SeekFeedbackOnRight;

    // Pauta 82: audio y subtítulos van por separado, cada icono
    // abre solo su lista y nunca las dos a la vez.
    [ObservableProperty]
    private bool _isAudioListVisible;

    [ObservableProperty]
    private bool _isSubtitleListVisible;

    // Con la barra lateral abierta el OSD no se oculta solo: la
    // flechita y el panel son parte del OSD (pauta 51).
    [ObservableProperty]
    private bool _suppressAutoHide;

    // Pista elegida en las listas (selección de la
    // CollectionView): al cambiar se avisa a la página.
    [ObservableProperty]
    private PlayerTrackOption? _selectedAudioTrack;

    [ObservableProperty]
    private PlayerTrackOption? _selectedSubtitleTrack;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseGlyph))]
    [NotifyPropertyChangedFor(nameof(ShowPlayGlyph))]
    private bool _isPlaying;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVod))]
    private bool _isLive = true;

    [ObservableProperty]
    private bool _hasSelection;

    [ObservableProperty]
    private string? _title;

    [ObservableProperty]
    private bool _hasNextEpisode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    private double _positionSeconds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemainingText))]
    [NotifyPropertyChangedFor(nameof(IsSeekEnabled))]
    private double _durationSeconds;

    public ObservableCollection<PlayerTrackOption> AudioTracks { get; } = [];

    public ObservableCollection<PlayerTrackOption> SubtitleTracks { get; } = [];

    public bool IsVod => !IsLive;

    public string PlayPauseGlyph => IsPlaying ? "❚❚" : "▶";

    // El play se dibuja con el glifo ▶ y la pausa con dos
    // barras (BoxView en la vista): el glifo ❚❚ salía
    // recortado a una sola barra en el móvil (captura de
    // David del 2027-01-01).
    public bool ShowPlayGlyph => !IsPlaying;

    // Seek solo en VOD con duración conocida: en directo no hay
    // barra, va el puntito rojo con «EN VIVO».
    public bool IsSeekEnabled => IsVod && DurationSeconds > 0;

    public string PositionText => FormatTime(TimeSpan.FromSeconds(PositionSeconds));

    public string RemainingText => DurationSeconds > 0
        ? $"-{FormatTime(TimeSpan.FromSeconds(Math.Max(0, DurationSeconds - PositionSeconds)))} / {FormatTime(TimeSpan.FromSeconds(DurationSeconds))}"
        : "--:--";

    // Cada icono solo ofrece audio si hay más de una pista y
    // subtítulos si hay alguna (con su opción «Desactivados»);
    // sin nada que elegir, el botón no sale.
    public bool HasAudioChoice => AudioTracks.Count > 1;

    public bool HasSubtitleChoice => SubtitleTracks.Count > 1;

    public bool IsTrackListVisible => IsAudioListVisible || IsSubtitleListVisible;

    // Filas que caben en la lista abierta: cinco a pantalla
    // completa y tres en el reproductor pequeño de Inicio, que
    // mide 220 de alto y con cinco la hoja se salía del vídeo
    // (la vista lo ajusta con SetMaxVisibleTrackRows).
    public int MaxVisibleTrackRows { get; private set; } = 5;

    // Altura de la lista abierta: hasta MaxVisibleTrackRows
    // filas visibles y scroll claro para el resto (pauta 82),
    // en vez de la altura fija que cortaba la lista en la
    // captura de David.
    public double TrackListHeight =>
        Math.Min(
            IsAudioListVisible ? AudioTracks.Count : SubtitleTracks.Count,
            MaxVisibleTrackRows) * TrackRowHeight;

    public void SetMaxVisibleTrackRows(int rows)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        if (MaxVisibleTrackRows == rows)
        {
            return;
        }

        MaxVisibleTrackRows = rows;
        OnPropertyChanged(nameof(TrackListHeight));
    }

    // Botón «Siguiente capítulo» abajo a la derecha en los
    // últimos 10 s de un episodio que tiene siguiente.
    public bool ShowNextEpisode =>
        HasNextEpisode
        && IsVod
        && DurationSeconds > 0
        && DurationSeconds - PositionSeconds <= NextEpisodeWindow.TotalSeconds;

    // Lo seleccionado ahora (canal en directo o VOD) y si suena:
    // lo llama el ViewModel dueño en cada cambio del coordinador.
    // entryNumber es la identidad de lo seleccionado (número de
    // entrada; null sin selección): si cambia, los datos del
    // contenido anterior (posición, pistas, siguiente capítulo)
    // se resetean para no enseñarlos sobre el nuevo. Pausar o
    // reanudar el mismo canal no resetea nada.
    public void SetSelection(
        string? title,
        bool isLive,
        bool isPlaying,
        int? entryNumber)
    {
        bool selectionChanged = _selectionEntryNumber != entryNumber;
        _selectionEntryNumber = entryNumber;
        Title = title;
        IsLive = isLive;
        IsPlaying = isPlaying;
        HasSelection = title is not null;
        if (!HasSelection)
        {
            IsVisible = false;
            ResetForNewSelection();
        }
        else if (selectionChanged)
        {
            ResetForNewSelection();
        }

        OnPropertyChanged(nameof(IsSeekEnabled));
        OnPropertyChanged(nameof(ShowNextEpisode));
        RestartAutoHide();
    }

    // Limpia todo lo que era del contenido anterior al cambiar de
    // selección: posición y duración, pistas y sus elegidas,
    // «Siguiente capítulo», las listas de pistas y un seek
    // a medias que ya no tiene sentido.
    private void ResetForNewSelection()
    {
        _seeking = false;
        CloseTrackLists();
        HasNextEpisode = false;
        PositionSeconds = 0;
        DurationSeconds = 0;
        AudioTracks.Clear();
        SubtitleTracks.Clear();
        _applyingTracks = true;
        try
        {
            SelectedAudioTrack = null;
            SelectedSubtitleTrack = null;
        }
        finally
        {
            _applyingTracks = false;
        }

        NotifyTrackChoicesChanged();
        OnPropertyChanged(nameof(TrackListHeight));
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(ShowNextEpisode));
    }

    // Posición y duración del reproductor nativo (sondeo de la
    // vista): mientras el usuario arrastra la barra no se pisa su
    // posición.
    public void UpdatePosition(TimeSpan position, TimeSpan duration)
    {
        DurationSeconds = duration > TimeSpan.Zero ? duration.TotalSeconds : 0;
        if (!_seeking)
        {
            PositionSeconds = Math.Max(0, position.TotalSeconds);
        }

        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(ShowNextEpisode));
    }

    // Pistas del stream actual, ya etiquetadas en español por el
    // manejador nativo. Los subtítulos traen «Desactivados» como
    // primera opción si hay alguna pista de texto.
    public void SetTracks(
        IReadOnlyList<PlayerTrackOption> audioTracks,
        IReadOnlyList<PlayerTrackOption> subtitleTracks)
    {
        ArgumentNullException.ThrowIfNull(audioTracks);
        ArgumentNullException.ThrowIfNull(subtitleTracks);
        AudioTracks.Clear();
        foreach (PlayerTrackOption track in audioTracks)
        {
            track.TapCommand = new RelayCommand(() => ChooseAudioTrack(track));
            AudioTracks.Add(track);
        }

        SubtitleTracks.Clear();
        foreach (PlayerTrackOption track in subtitleTracks)
        {
            track.TapCommand = new RelayCommand(() => ChooseSubtitleTrack(track));
            SubtitleTracks.Add(track);
        }

        _applyingTracks = true;
        try
        {
            SelectedAudioTrack = AudioTracks.FirstOrDefault(track => track.IsSelected);
            SelectedSubtitleTrack = SubtitleTracks.FirstOrDefault(track => track.IsSelected);
        }
        finally
        {
            _applyingTracks = false;
        }

        NotifyTrackChoicesChanged();
        if ((IsAudioListVisible && !HasAudioChoice)
            || (IsSubtitleListVisible && !HasSubtitleChoice))
        {
            // Ya no hay nada que elegir en la lista abierta (p. ej.
            // el nuevo contenido trae una sola pista): no se queda
            // abierta vacía sobre el vídeo.
            CloseTrackLists();
        }

        OnPropertyChanged(nameof(TrackListHeight));
    }

    public void SetHasNextEpisode(bool hasNextEpisode)
    {
        HasNextEpisode = hasNextEpisode;
        OnPropertyChanged(nameof(ShowNextEpisode));
    }

    // Tocar el vídeo enseña el OSD (con su flechita lateral en
    // pantalla completa) o lo oculta si ya estaba.
    public void ToggleVisible()
    {
        if (!HasSelection)
        {
            return;
        }

        IsVisible = !IsVisible;
        if (!IsVisible)
        {
            CloseTrackLists();
        }

        RestartAutoHide();
    }

    public void Show()
    {
        if (!HasSelection)
        {
            return;
        }

        IsVisible = true;
        RestartAutoHide();
    }

    // Arrastre de la barra de progreso: mientras se arrastra el
    // OSD no se oculta solo, y al soltar se pide el seek a esa
    // posición.
    public void BeginSeek()
    {
        _seeking = true;
        RestartAutoHide();
    }

    public void EndSeek(double positionSeconds)
    {
        _seeking = false;
        // Solo VOD con duración conocida y un valor finito, dentro
        // de la duración: un seek en directo, un NaN del slider o
        // un valor fuera de rango no deben mover la reproducción.
        if (IsSeekEnabled && double.IsFinite(positionSeconds))
        {
            PositionSeconds = Math.Clamp(positionSeconds, 0, DurationSeconds);
            SeekRequested?.Invoke(this, TimeSpan.FromSeconds(PositionSeconds));
        }

        RestartAutoHide();
    }

    // Doble toque en el vídeo (decisión de David del
    // 2027-01-01): avanza o retrocede el intervalo de Ajustes
    // desde la posición actual, sin salir de la duración, y
    // enseña el OSD para que se vea el salto de tiempo. En
    // directo o sin duración conocida no hace nada.
    public void SeekBy(TimeSpan delta)
    {
        if (!IsSeekEnabled)
        {
            return;
        }

        PositionSeconds = Math.Clamp(
            PositionSeconds + delta.TotalSeconds,
            0,
            DurationSeconds);
        SeekRequested?.Invoke(this, TimeSpan.FromSeconds(PositionSeconds));
        SeekFeedbackOnRight = delta > TimeSpan.Zero;
        SeekFeedbackText =
            $"{(SeekFeedbackOnRight ? "▶▶" : "◀◀")} {(int)Math.Abs(delta.TotalSeconds)} s";
        IsSeekFeedbackVisible = true;
        int generation = ++_seekFeedbackGeneration;
        _seekFeedbackTimer?.Dispose();
        _seekFeedbackTimer = _timeProvider.CreateTimer(
            static state =>
            {
                (PlayerOsdViewModel viewModel, int armedGeneration) =
                    ((PlayerOsdViewModel, int))state!;
                viewModel.OnSeekFeedbackTimerExpired(armedGeneration);
            },
            (this, generation),
            TimeSpan.FromMilliseconds(800),
            Timeout.InfiniteTimeSpan);
        Show();
    }

    private void OnSeekFeedbackTimerExpired(int generation) =>
        _uiDispatcher(() =>
        {
            if (generation == _seekFeedbackGeneration)
            {
                IsSeekFeedbackVisible = false;
            }
        });

    public static string FormatTime(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
        {
            time = TimeSpan.Zero;
        }

        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes}:{time.Seconds:00}";
    }

    [RelayCommand]
    private void PlayPause()
    {
        PlayPauseRequested?.Invoke(this, EventArgs.Empty);
        RestartAutoHide();
    }

    [RelayCommand]
    private void Stop() => StopRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Fullscreen() => FullscreenRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void NextEpisode() => NextEpisodeRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ToggleAudioList()
    {
        // Sin elección no se abre una lista vacía (el icono ni
        // sale); cerrar la abierta siempre vale.
        if (!IsAudioListVisible && !HasAudioChoice)
        {
            return;
        }

        IsAudioListVisible = !IsAudioListVisible;
        IsSubtitleListVisible = false;
        RestartAutoHide();
    }

    [RelayCommand]
    private void ToggleSubtitleList()
    {
        if (!IsSubtitleListVisible && !HasSubtitleChoice)
        {
            return;
        }

        IsSubtitleListVisible = !IsSubtitleListVisible;
        IsAudioListVisible = false;
        RestartAutoHide();
    }

    private void CloseTrackLists()
    {
        IsAudioListVisible = false;
        IsSubtitleListVisible = false;
    }

    // Toque en una fila de audio: si es otra pista, cambiar la
    // selección ya avisa y cierra (OnSelectedAudioTrackChanged);
    // si es la que ya suena, la selección no cambia y hay que
    // cerrar a mano, sin reaplicar la pista. El toque y la
    // selección del CollectionView llegan los dos, en el orden
    // que sea, y el segundo se encuentra la pista ya elegida:
    // cierra sin duplicar el aviso.
    private void ChooseAudioTrack(PlayerTrackOption track)
    {
        if (SelectedAudioTrack == track)
        {
            CloseTrackLists();
            RestartAutoHide();
        }
        else
        {
            SelectedAudioTrack = track;
        }
    }

    private void ChooseSubtitleTrack(PlayerTrackOption track)
    {
        if (SelectedSubtitleTrack == track)
        {
            CloseTrackLists();
            RestartAutoHide();
        }
        else
        {
            SelectedSubtitleTrack = track;
        }
    }

    private void NotifyTrackChoicesChanged()
    {
        OnPropertyChanged(nameof(HasAudioChoice));
        OnPropertyChanged(nameof(HasSubtitleChoice));
    }

    private void RestartAutoHide()
    {
        // La generación avanza en cada rearme: un callback ya en
        // vuelo del temporizador anterior (dispuesto, pero su
        // hilo ya entró) no debe ocultar el OSD tras la
        // interacción que rearmó.
        int generation = ++_autoHideGeneration;
        _autoHideTimer?.Dispose();
        _autoHideTimer = null;
        if (IsVisible && IsPlaying && !IsTrackListVisible && !SuppressAutoHide && !_seeking)
        {
            _autoHideTimer = _timeProvider.CreateTimer(
                static state =>
                {
                    (PlayerOsdViewModel viewModel, int armedGeneration) =
                        ((PlayerOsdViewModel, int))state!;
                    viewModel.OnAutoHideTimerExpired(armedGeneration);
                },
                (this, generation),
                AutoHideDelay,
                Timeout.InfiniteTimeSpan);
        }
    }

    // El temporizador vence en un hilo del pool: el cambio de
    // IsVisible se aplica en el hilo de UI, y la generación se
    // vuelve a comprobar allí, por si hubo una interacción entre
    // el vencimiento y la aplicación.
    private void OnAutoHideTimerExpired(int generation) =>
        _uiDispatcher(() =>
        {
            if (generation == _autoHideGeneration
                && IsPlaying
                && !IsTrackListVisible
                && !SuppressAutoHide
                && !_seeking)
            {
                IsVisible = false;
            }
        });

    partial void OnIsPlayingChanged(bool value) => RestartAutoHide();

    partial void OnIsAudioListVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsTrackListVisible));
        OnPropertyChanged(nameof(TrackListHeight));
        RestartAutoHide();
    }

    partial void OnIsSubtitleListVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsTrackListVisible));
        OnPropertyChanged(nameof(TrackListHeight));
        RestartAutoHide();
    }

    partial void OnSuppressAutoHideChanged(bool value) => RestartAutoHide();

    partial void OnSelectedAudioTrackChanged(PlayerTrackOption? value)
    {
        if (value is not null && !_applyingTracks)
        {
            CloseTrackLists();
            AudioTrackSelected?.Invoke(this, value);
            RestartAutoHide();
        }
    }

    partial void OnSelectedSubtitleTrackChanged(PlayerTrackOption? value)
    {
        if (value is not null && !_applyingTracks)
        {
            CloseTrackLists();
            SubtitleTrackSelected?.Invoke(this, value);
            RestartAutoHide();
        }
    }
}
