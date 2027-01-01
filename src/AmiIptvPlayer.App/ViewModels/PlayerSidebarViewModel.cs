using System.Collections.ObjectModel;
using AmiIptvParser;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.App.ViewModels;

// Barra lateral del reproductor a pantalla completa (pauta 51):
// tocar el vídeo enseña el OSD y en el borde izquierdo va una
// flechita como tirador; al darle, el panel se abre deslizándose
// hacia la derecha (la transición la hace la página) y permite
// cambiar sin salir: si suena un canal, canales con flechas de
// grupo arriba y variantes como en Canales; si suena una
// película, grupos y películas igual; si suena un episodio,
// solo las temporadas y episodios de esa serie, nada más. Se
// abre en el grupo desde el que se abrió lo que suena y
// posicionado en su fila (también en series), no en «Todos»
// desde el principio (decisión de David del 2027-01-01). Solo
// se crean los objetos de la ventana visible y al hacer scroll
// se piden los siguientes o los anteriores (pauta 70), nunca
// todo el catálogo.
public sealed partial class PlayerSidebarViewModel : ObservableObject
{
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly ILogger<PlayerSidebarViewModel> _logger;
    private readonly ILogService? _logService;

    // Serie en curso cuando suena un episodio: temporadas ya
    // ordenadas con sus episodios visibles, para crear solo las
    // filas de la ventana pedida.
    private IReadOnlyList<(string Label, IReadOnlyList<PlaylistEntry> Episodes)> _seriesSeasons = [];
    private DomainContentKind _mode = DomainContentKind.Live;
    private int _total;
    private int _loadSequence;
    private bool _loadingMore;
    private bool _loadingPrevious;

    // Ventana cargada [inicio, fin) dentro del total: al abrir
    // posicionado en lo que suena no empieza en 0, y el scroll
    // carga hacia abajo y hacia arriba desde ahí.
    private int _windowStart;
    private int _windowEnd;
    private int _currentIndex = -1;

    public PlayerSidebarViewModel(
        ChannelsViewModel channelsViewModel,
        ILogger<PlayerSidebarViewModel> logger,
        ILogService? logService = null)
    {
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(logger);
        _channelsViewModel = channelsViewModel;
        _logger = logger;
        _logService = logService;
    }

    // Al reproducir una fila el panel se cierra: la página escucha
    // este evento para deslizarlo fuera y restaurar la flechita y
    // el auto-hide del OSD, que poner IsOpen a false por sí solo
    // no sincroniza.
    public event EventHandler? CloseRequested;

    public ObservableCollection<PlayerSidebarRowViewModel> Rows { get; } = [];

    // Fila de lo que suena dentro de la ventana cargada, para
    // que la vista la posicione al abrir el panel. Respaldo
    // por índice: si la marca IsCurrent no casa (variante),
    // la posición calculada al abrir sigue valiendo.
    public PlayerSidebarRowViewModel? CurrentRow =>
        Rows.FirstOrDefault(row => row.IsCurrent)
        ?? (_currentIndex >= _windowStart && _currentIndex < _windowEnd
            ? Rows[_currentIndex - _windowStart]
            : null);

    // Índice de lo que suena dentro de la ventana cargada,
    // para posicionar por índice: el scroll por item no
    // siempre aterriza si la fila aún no está realizada
    // (prueba en el móvil del 2027-01-01: se quedó unas filas
    // antes de Aladdín).
    public int CurrentRowIndex
    {
        get
        {
            for (int i = 0; i < Rows.Count; i++)
            {
                if (Rows[i].IsCurrent)
                {
                    return i;
                }
            }

            return _currentIndex >= _windowStart && _currentIndex < _windowEnd
                ? _currentIndex - _windowStart
                : -1;
        }
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isBusy;

    // Grupo marcado arriba (canales y películas): al abrir, el
    // grupo de lo que suena. En serie no hay grupos: el
    // encabezado es el título de la serie.
    [ObservableProperty]
    private string _groupName = ChannelsViewModel.AllGroupsLabel;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoGroups))]
    private bool _hasGroups = true;

    public bool HasNoGroups => !HasGroups;

    [ObservableProperty]
    private string _headerTitle = string.Empty;

    public void Close() => IsOpen = false;

    // Prepara y abre el panel para lo que suena: modo según el
    // tipo, grupo desde el que se abrió (el de lo que suena, si
    // sigue existiendo) y ventana posicionada en su fila.
    public async Task OpenForAsync(ChannelItemViewModel current, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(current);
        _mode = current.Channel.Kind;
        HasGroups = _mode is not DomainContentKind.Episode;
        GroupName = ChannelsViewModel.AllGroupsLabel;
        if (HasGroups && !string.IsNullOrWhiteSpace(current.Group))
        {
            IReadOnlyList<string> groups = await Task.Run(GroupNames, cancellationToken);
            if (groups.Contains(current.Group))
            {
                GroupName = current.Group;
            }
        }
        HeaderTitle = _mode switch
        {
            DomainContentKind.Movie => "Películas",
            DomainContentKind.Episode => SeriesGrouping.BaseTitle(current.Title),
            _ => "Canales",
        };
        IsOpen = true;
        await ReloadWindowAsync(current, cancellationToken);
    }

    [RelayCommand]
    private async Task PreviousGroupAsync(CancellationToken cancellationToken) =>
        await CycleGroupAsync(-1, cancellationToken);

    [RelayCommand]
    private async Task NextGroupAsync(CancellationToken cancellationToken) =>
        await CycleGroupAsync(1, cancellationToken);

    // Siguiente ventana al hacer scroll (pauta 70): sin spinner de
    // página, con guard de concurrencia y secuencia.
    [RelayCommand]
    private async Task LoadMoreAsync(CancellationToken cancellationToken)
    {
        if (_loadingMore || !SidebarWindow.HasMore(_total, _windowEnd))
        {
            return;
        }

        _loadingMore = true;
        try
        {
            int sequence = _loadSequence;
            int skip = _windowEnd;
            (List<PlayerSidebarRowViewModel> rows, _) = await Task.Run(
                () => QueryRows(skip, ChannelsViewModel.WindowSize),
                cancellationToken);
            if (sequence != _loadSequence || !IsOpen)
            {
                return;
            }

            foreach (PlayerSidebarRowViewModel row in rows)
            {
                Rows.Add(row);
            }

            _windowEnd += rows.Count;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogLoadFailed(ex);
        }
        finally
        {
            _loadingMore = false;
        }
    }

    // Ventana anterior al hacer scroll hacia arriba desde la
    // posición de apertura: sin ella, lo anterior a lo que
    // suena no se podría ver.
    [RelayCommand]
    private async Task LoadPreviousAsync(CancellationToken cancellationToken)
    {
        if (_loadingPrevious || _windowStart <= 0)
        {
            return;
        }

        _loadingPrevious = true;
        try
        {
            int sequence = _loadSequence;
            int skip = Math.Max(0, _windowStart - ChannelsViewModel.WindowSize);
            int take = _windowStart - skip;
            (List<PlayerSidebarRowViewModel> rows, _) = await Task.Run(
                () => QueryRows(skip, take),
                cancellationToken);
            if (sequence != _loadSequence || !IsOpen)
            {
                return;
            }

            for (int i = rows.Count - 1; i >= 0; i--)
            {
                Rows.Insert(0, rows[i]);
            }

            _windowStart = skip;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogLoadFailed(ex);
        }
        finally
        {
            _loadingPrevious = false;
        }
    }

    // Tocar una fila reproduce sin salir de pantalla completa
    // (con selector de variantes si es un canal agrupado, como en
    // Canales) y el panel se cierra para verlo.
    [RelayCommand]
    private async Task PlayRowAsync(PlayerSidebarRowViewModel row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Item is null)
        {
            return;
        }

        bool played = await _channelsViewModel.PlayFromPlayerSidebarAsync(row.Item, cancellationToken);
        if (played)
        {
            IsOpen = false;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task CycleGroupAsync(int delta, CancellationToken cancellationToken)
    {
        if (!HasGroups)
        {
            return;
        }

        IReadOnlyList<string> groups = await Task.Run(GroupNames, cancellationToken);
        GroupName = SidebarWindow.CycleGroup(groups, GroupName, delta);
        await ReloadWindowAsync(current: null, cancellationToken);
    }

    private IReadOnlyList<string> GroupNames()
    {
        IReadOnlyList<string> groups = _mode is DomainContentKind.Movie
            ? _channelsViewModel.MovieGroupNames()
            : _channelsViewModel.LiveGroupNames();
        return [ChannelsViewModel.AllGroupsLabel, .. groups];
    }

    private async Task ReloadWindowAsync(
        ChannelItemViewModel? current,
        CancellationToken cancellationToken)
    {
        int sequence = ++_loadSequence;
        IsBusy = true;
        try
        {
            await Task.Yield();
            (List<PlayerSidebarRowViewModel> rows, int total, int start, int index) =
                await Task.Run(
                    () => LoadFirstWindow(current),
                    cancellationToken);
            if (sequence != _loadSequence)
            {
                return;
            }

            _total = total;
            _windowStart = start;
            _windowEnd = start + rows.Count;
            _currentIndex = index;
            string modeName = _mode.ToString();
            bool currentMarked = rows.Any(row => row.IsCurrent);
            LogSidebarOpened(modeName, GroupName, index, total, start, currentMarked);
            // Al fichero de depuración va por ILogService, como
            // el resto de la app: el ILogger de este ViewModel
            // no llegaba al fichero (log de David del
            // 2027-01-01 sin ni una línea del panel).
            _logService?.LogInfo(
                "Panel lateral",
                $"Abierto: modo {modeName}, grupo {GroupName}, "
                + $"índice de lo que suena {index} de {total}, "
                + $"ventana desde {start}, fila marcada {currentMarked}.");
            Rows.Clear();
            foreach (PlayerSidebarRowViewModel row in rows)
            {
                Rows.Add(row);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogLoadFailed(ex);
        }
        finally
        {
            if (sequence == _loadSequence)
            {
                IsBusy = false;
            }
        }
    }

    // Primera ventana: en serie se resuelven primero sus
    // temporadas (índice de la librería, sin crear items) y las
    // filas salen de ahí; en canal/película, consulta por ventana
    // al catálogo. Filas y total salen de la misma consulta: pedir
    // el total aparte con una ventana de tamaño 0 lanzaba en la
    // librería (Take debe ser positivo), la excepción se tragaba
    // al cargar y el panel quedaba vacío con solo el encabezado
    // (prueba en el móvil de la PR #7).
    private (List<PlayerSidebarRowViewModel> Rows, int Total, int Start, int Index)
        LoadFirstWindow(ChannelItemViewModel? current)
    {
        if (_mode is DomainContentKind.Episode && current is not null)
        {
            _seriesSeasons = _channelsViewModel.SeriesSidebarSeasons(current);
            int seriesTotal = _seriesSeasons.Sum(season => season.Episodes.Count + 1);
            int index = SeriesIndexOf(current);
            int start = WindowStartFor(index, seriesTotal);
            (List<PlayerSidebarRowViewModel> seriesRows, _) =
                QueryRows(start, ChannelsViewModel.WindowSize);
            return (seriesRows, seriesTotal, start, index);
        }

        if (current is not null
            && string.Equals(GroupName, current.Group, StringComparison.Ordinal))
        {
            (int index, int total) = _channelsViewModel.SidebarIndexOf(current);
            int start = WindowStartFor(index, total);
            (List<PlayerSidebarRowViewModel> rows, int queryTotal) =
                QueryRows(start, ChannelsViewModel.WindowSize);
            return (rows, queryTotal, start, index);
        }

        (List<PlayerSidebarRowViewModel> firstRows, int firstTotal) =
            QueryRows(0, ChannelsViewModel.WindowSize);
        return (firstRows, firstTotal, 0, -1);
    }

    // Inicio de la ventana de apertura: lo que suena queda a
    // unas filas del principio de la ventana, para verlo con
    // contexto sin cargar todo lo anterior.
    // La ventana arranca solo dos filas antes de lo que
    // suena: así queda visible al abrir aunque el scroll de
    // posicionado no aterrice, y lo anterior se carga al
    // subir (con diez filas antes quedaba bajo el pliegue,
    // prueba en el móvil del 2027-01-01).
    private static int WindowStartFor(int index, int total) =>
        index < 0
            ? 0
            : Math.Clamp(
                index - 2,
                0,
                Math.Max(0, total - ChannelsViewModel.WindowSize));

    // Posición del episodio que suena en las filas de su serie
    // (encabezados de temporada incluidos).
    private int SeriesIndexOf(ChannelItemViewModel current)
    {
        int index = 0;
        foreach ((string _, IReadOnlyList<PlaylistEntry> episodes) in _seriesSeasons)
        {
            index++;
            foreach (PlaylistEntry episode in episodes)
            {
                if (episode.Number == current.Channel.Number)
                {
                    return index;
                }

                index++;
            }
        }

        return -1;
    }

    private (List<PlayerSidebarRowViewModel> Rows, int Total) QueryRows(int skip, int take)
    {
        if (_mode is DomainContentKind.Episode)
        {
            int seriesTotal = _seriesSeasons.Sum(season => season.Episodes.Count + 1);
            return (SeriesRows(skip, take), seriesTotal);
        }

        (IReadOnlyList<ChannelItemViewModel> items, int total) = _mode is DomainContentKind.Movie
            ? _channelsViewModel.QueryMoviesWindow(GroupName, null, skip, take)
            : _channelsViewModel.QueryLiveWindow(GroupName, skip, take);
        int currentNumber = _channelsViewModel.CurrentPlaybackEntryNumber;
        var rows = items
            .Select(item => new PlayerSidebarRowViewModel(item.Title, item, PlayRowCommand)
            {
                IsCurrent = IsCurrentItem(item, currentNumber),
            })
            .ToList();
        return (rows, total);
    }

    // Filas de la serie en ventana: encabezado de temporada y sus
    // episodios, creando solo los items de la ventana pedida.
    private List<PlayerSidebarRowViewModel> SeriesRows(int skip, int take)
    {
        var rows = new List<PlayerSidebarRowViewModel>();
        int index = 0;
        foreach ((string label, IReadOnlyList<PlaylistEntry> episodes) in _seriesSeasons)
        {
            if (index >= skip && rows.Count < take)
            {
                rows.Add(new PlayerSidebarRowViewModel(label, null, null));
            }

            index++;
            foreach (PlaylistEntry episode in episodes)
            {
                if (index >= skip && rows.Count < take)
                {
                    ChannelItemViewModel item = _channelsViewModel.CreateItem(episode);
                    rows.Add(new PlayerSidebarRowViewModel(item.Title, item, PlayRowCommand)
                    {
                        IsCurrent = IsCurrentItem(
                            item,
                            _channelsViewModel.CurrentPlaybackEntryNumber),
                    });
                }

                index++;
                if (rows.Count >= take && index > skip + take)
                {
                    return rows;
                }
            }
        }

        return rows;
    }

    // Fila de lo que suena: el representante del grupo o
    // cualquiera de sus variantes, porque al elegir una variante
    // en el selector lo que suena es esa, no el representante.
    private static bool IsCurrentItem(ChannelItemViewModel item, int currentNumber) =>
        item.Channel.Number == currentNumber
        || (item.Variants?.Any(variant => variant.Channel.Number == currentNumber) ?? false);

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the player sidebar.")]
    private partial void LogLoadFailed(Exception exception);

    // Diagnóstico del posicionado al abrir (prueba en el móvil
    // del 2027-01-01: se veía incrementar la lista sin quedar
    // en lo que suena): modo, grupo, índice de lo que suena,
    // total, inicio de ventana y si la fila quedó marcada.
    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Player sidebar opened: mode {Mode}, group {Group}, current index {Index} of {Total}, window starts at {Start}, current row marked {CurrentMarked}.")]
    private partial void LogSidebarOpened(
        string mode,
        string group,
        int index,
        int total,
        int start,
        bool currentMarked);
}
