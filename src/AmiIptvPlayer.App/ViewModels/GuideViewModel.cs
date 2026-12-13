using System.Collections.ObjectModel;
using AmiIptvParser;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

// Guía EPG de la lista activa (pauta 69): parrilla por horas con los
// canales en directo del grupo elegido, consultados por ventana al
// catálogo de AmiIptvParser (pauta 70: solo se crean las filas que se
// ven más las siguientes y al hacer scroll se piden las próximas, sin
// construir la parrilla entera de una lista enorme). La agrupación de
// repetidos y el filtro de adultos los aplica el catálogo con las
// opciones de Ajustes.
public sealed partial class GuideViewModel : ObservableObject
{
    // Filas por ventana: las visibles más las siguientes.
    public const int RowWindowSize = ChannelsViewModel.WindowSize;

    private readonly ChannelsViewModel _channelsViewModel;
    private readonly IEpgService _epgService;
    private readonly PlayerViewModel _playerViewModel;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GuideViewModel> _logger;
    private readonly IChannelVariantPicker? _variantPicker;
    private bool _initialized;

    // Igual que en ChannelsViewModel: mientras se navega al reproductor,
    // un segundo toque se ignora para no apilar dos PlayerPage.
    private bool _navigatingToPlayer;

    // Reconstrucción de la parrilla (pauta 59): secuencia y contador
    // del spinner; solo aplica la última reconstrucción lanzada.
    private int _buildSequence;
    private int _busyCount;
    private bool _suppressGroupRebuild;

    // Ventana de filas (pauta 70): guía en uso, desde dónde sigue la
    // consulta de canales y cuántos canales tiene el grupo.
    private EpgGuide? _guide;
    private int _nextSkip;
    private int _totalChannels;
    private bool _loadingMore;

    public GuideViewModel(
        ChannelsViewModel channelsViewModel,
        IEpgService epgService,
        PlayerViewModel playerViewModel,
        TimeProvider timeProvider,
        ILogger<GuideViewModel> logger,
        IChannelVariantPicker? variantPicker = null)
    {
        ArgumentNullException.ThrowIfNull(channelsViewModel);
        ArgumentNullException.ThrowIfNull(epgService);
        ArgumentNullException.ThrowIfNull(playerViewModel);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _channelsViewModel = channelsViewModel;
        _epgService = epgService;
        _playerViewModel = playerViewModel;
        _timeProvider = timeProvider;
        _logger = logger;
        _variantPicker = variantPicker;
    }

    public ObservableCollection<string> GroupNames { get; } = [];

    public ObservableCollection<GuideRow> Rows { get; } = [];

    [ObservableProperty]
    private string _selectedGroupName = ChannelsViewModel.AllGroupsLabel;

    [ObservableProperty]
    private GuideProgrammeItem? _selectedProgramme;

    [ObservableProperty]
    private string? _selectedChannelTitle;

    [ObservableProperty]
    private string? _selectedProgrammeInfo;

    [ObservableProperty]
    private bool _isLiveSelected;

    // Texto de la ficha según el momento del programa elegido (pauta
    // 75): pasado, en emisión o futuro. Antes todo lo no directo
    // decía «aún no se está emitiendo», también lo ya emitido.
    [ObservableProperty]
    private string? _selectedProgrammeStatusText;

    [ObservableProperty]
    private bool _hasSelection;

    public bool HasNoSelection => !HasSelection;

    public bool IsNotLiveSelected => !IsLiveSelected;

    [ObservableProperty]
    private bool _hasEpg;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _statusMessage;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        await LoadAsync(cancellationToken);
    }

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        _initialized = false;
        await InitializeAsync(cancellationToken);
    }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        BeginBusy();
        StatusMessage = "Cargando guía…";
        try
        {
            await Task.Yield();
            await _channelsViewModel.InitializeAsync(cancellationToken);
            await _channelsViewModel.EnsureDisplaySettingsAsync(cancellationToken);
            GroupNames.Clear();
            GroupNames.Add(ChannelsViewModel.AllGroupsLabel);
            foreach (string group in _channelsViewModel.LiveGroupNames())
            {
                GroupNames.Add(group);
            }

            if (!GroupNames.Contains(SelectedGroupName))
            {
                _suppressGroupRebuild = true;
                try
                {
                    SelectedGroupName = ChannelsViewModel.AllGroupsLabel;
                }
                finally
                {
                    _suppressGroupRebuild = false;
                }
            }

            await BuildRowsAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudo cargar la guía.";
            LogLoadFailed(ex);
        }
        finally
        {
            EndBusy();
        }
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            SavedPlaylist? active = _channelsViewModel.ActivePlaylist;
            if (active is null)
            {
                StatusMessage = "Sin EPG — configúrala en «Mis listas».";
                return;
            }

            Result<EpgGuide> result = await _epgService.RefreshAsync(active, cancellationToken);
            if (result.IsFailure)
            {
                StatusMessage = result.DomainError?.Message ?? "No se pudo refrescar la guía.";
                return;
            }

            await BuildRowsAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "No se pudo refrescar la guía.";
            LogRefreshFailed(ex);
        }
    }

    // Primera ventana de filas del grupo elegido, con spinner de quien
    // llama (LoadAsync / cambio de grupo).
    private async Task BuildRowsAsync(CancellationToken cancellationToken)
    {
        int sequence = ++_buildSequence;
        SavedPlaylist? active = _channelsViewModel.ActivePlaylist;
        EpgGuide? guide = active is null
            ? null
            : await _epgService.GetCachedGuideAsync(active, cancellationToken);
        if (sequence != _buildSequence)
        {
            return;
        }

        _guide = guide;
        HasEpg = guide is not null;
        HasSelection = false;
        SelectedProgramme = null;
        SelectedChannelTitle = null;
        IsLiveSelected = false;
        SelectedProgrammeInfo = null;
        SelectedProgrammeStatusText = null;
        Rows.Clear();
        _nextSkip = 0;
        _totalChannels = 0;
        if (guide is null)
        {
            StatusMessage = "Sin EPG — configúrala en «Mis listas».";
            return;
        }

        StatusMessage = null;
        // Snapshot del grupo antes de salir del hilo de UI: el
        // delegado no debe leer la propiedad cuando corra.
        string groupName = SelectedGroupName;
        (List<GuideRow> rows, int nextSkip, int totalChannels) =
            await Task.Run(() => LoadRowWindow(guide, groupName, skip: 0));
        if (sequence != _buildSequence)
        {
            return;
        }

        _nextSkip = nextSkip;
        _totalChannels = totalChannels;

        foreach (GuideRow row in rows)
        {
            Rows.Add(row);
        }

        if (Rows.Count == 0)
        {
            StatusMessage = "EPG no disponible para estos canales.";
        }
    }

    // Siguiente ventana de filas al hacer scroll: se consultan los
    // próximos canales al catálogo fuera del hilo de UI y solo se
    // crean esas filas (pauta 70).
    [RelayCommand]
    private async Task LoadMoreRowsAsync()
    {
        if (_loadingMore || _guide is null || _nextSkip >= _totalChannels)
        {
            return;
        }

        int sequence = _buildSequence;
        string groupName = SelectedGroupName;
        int skip = _nextSkip;
        EpgGuide guide = _guide;
        _loadingMore = true;
        try
        {
            (List<GuideRow> rows, int nextSkip, int totalChannels) =
                await Task.Run(() => LoadRowWindow(guide, groupName, skip));
            if (sequence != _buildSequence || groupName != SelectedGroupName || skip != _nextSkip)
            {
                return;
            }

            _nextSkip = nextSkip;
            _totalChannels = totalChannels;

            foreach (GuideRow row in rows)
            {
                Rows.Add(row);
            }
        }
        finally
        {
            _loadingMore = false;
        }
    }

    // Filas de una ventana: se piden canales al catálogo en tandas
    // hasta juntar una ventana de filas con programas o agotar el
    // grupo (con tope de tandas por ventana, para no recorrer un grupo
    // enorme sin EPG de una vez; el scroll sigue pidiendo). Devuelve
    // también desde dónde sigue la consulta y el total del grupo; no
    // toca el estado, que aplica quien llama si la ventana sigue
    // siendo la vigente.
    private (List<GuideRow> Rows, int NextSkip, int TotalChannels) LoadRowWindow(
        EpgGuide guide,
        string groupName,
        int skip)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset windowEnd = now.AddHours(4);
        var rows = new List<GuideRow>();
        int currentSkip = skip;
        int totalChannels = 0;
        for (int chunk = 0; chunk < 10 && rows.Count < RowWindowSize; chunk++)
        {
            (IReadOnlyList<ChannelItemViewModel> channels, int total) =
                _channelsViewModel.QueryLiveWindow(groupName, currentSkip, RowWindowSize);
            totalChannels = total;
            if (channels.Count == 0)
            {
                currentSkip = total;
                break;
            }

            currentSkip += channels.Count;
            foreach (ChannelItemViewModel channel in channels)
            {
                // Pauta 75: la parrilla empieza en el programa que se
                // está emitiendo ahora, sin programas pasados (antes
                // la ventana abría 30 min atrás y salía el anterior).
                var programmes = _channelsViewModel.FindProgrammesFor(guide, channel.Channel)
                    .Where(programme => programme.End > now && programme.Start < windowEnd)
                    .OrderBy(programme => programme.Start)
                    .ToList();
                if (programmes.Count == 0)
                {
                    continue;
                }

                var items = programmes.Select(programme => new GuideProgrammeItem(
                    channel,
                    programme,
                    Math.Max(60, programme.End.Subtract(programme.Start).TotalMinutes * 3),
                    programme.IsLiveAt(now),
                    SelectProgrammeCommand)).ToList();
                rows.Add(new GuideRow(channel, items));
            }

            if (currentSkip >= total)
            {
                break;
            }
        }

        return (rows, currentSkip, totalChannels);
    }

    [RelayCommand]
    private void SelectProgramme(GuideProgrammeItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (StatusMessage == PlayerViewModel.PlaybackErrorMessage)
        {
            StatusMessage = null;
        }

        SelectedProgramme = item;
        SelectedChannelTitle = item.Channel.Title;
        // El momento se juzga al tocar, no al construir la parrilla:
        // un programa puede haber empezado o terminado desde entonces.
        DateTimeOffset now = _timeProvider.GetUtcNow();
        IsLiveSelected = item.Programme.IsLiveAt(now);
        SelectedProgrammeStatusText = ProgrammeStatusText(item.Programme, now);
        HasSelection = true;
        string time = item.TimeRange;
        string category = string.IsNullOrWhiteSpace(item.Programme.Category) ? string.Empty : $"\nGénero: {item.Programme.Category}";
        string description = string.IsNullOrWhiteSpace(item.Programme.Description) ? string.Empty : $"\n\n{item.Programme.Description}";
        SelectedProgrammeInfo = $"{item.Title}\nHora: {time}{category}{description}";
    }

    // Estado temporal de un programa para su ficha (pauta 75).
    public static string ProgrammeStatusText(EpgProgramme programme, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(programme);
        if (programme.IsLiveAt(now))
        {
            return "Se está emitiendo ahora.";
        }

        return programme.End <= now
            ? "Este programa ya se emitió."
            : "Este programa aún no se está emitiendo.";
    }

    // Solo se puede reproducir lo que se está emitiendo ahora, no a
    // futuro ni lo ya emitido.
    [RelayCommand]
    private async Task PlaySelectedAsync(CancellationToken cancellationToken)
    {
        if (SelectedProgramme is null
            || !SelectedProgramme.Programme.IsLiveAt(_timeProvider.GetUtcNow()))
        {
            return;
        }

        if (_navigatingToPlayer)
        {
            return;
        }

        _navigatingToPlayer = true;
        try
        {
            ChannelItemViewModel? toPlay = await ResolveVariantAsync(SelectedProgramme.Channel, cancellationToken);
            if (toPlay is null)
            {
                return;
            }

            await _playerViewModel.PlayChannelAsync(toPlay, cancellationToken);
            await Shell.Current.GoToAsync("PlayerPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = PlayerViewModel.PlaybackErrorMessage;
            LogPlayFailed(ex);
        }
        finally
        {
            _navigatingToPlayer = false;
        }
    }

    // Con más de una variante, el usuario elige cuál reproducir por su
    // etiqueta única; sin selector se reproduce el representante.
    private async Task<ChannelItemViewModel?> ResolveVariantAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        if (!channel.IsLive || channel.Variants is not { Count: > 1 } variants || _variantPicker is null)
        {
            return channel;
        }

        IReadOnlyList<string> labels = channel.VariantLabels
            ?? variants.Select(item => item.Title).ToList();
        int? chosen = await _variantPicker.PickVariantAsync(labels, cancellationToken);
        return chosen is { } index && index >= 0 && index < variants.Count
            ? variants[index]
            : null;
    }

    // Cambio de grupo: la parrilla se reconstruye con spinner.
    private async Task RebuildRowsWithSpinnerAsync(CancellationToken cancellationToken)
    {
        BeginBusy();
        try
        {
            await Task.Yield();
            await BuildRowsAsync(cancellationToken);
        }
        finally
        {
            EndBusy();
        }
    }

    private void BeginBusy()
    {
        _busyCount++;
        IsBusy = true;
    }

    private void EndBusy()
    {
        _busyCount = Math.Max(0, _busyCount - 1);
        IsBusy = _busyCount > 0;
    }

    partial void OnSelectedGroupNameChanged(string value)
    {
        if (!_initialized || _suppressGroupRebuild)
        {
            return;
        }

        _ = SafeFireAndForget.RunAsync(RebuildRowsWithSpinnerAsync(CancellationToken.None), _logger);
    }

    partial void OnHasSelectionChanged(bool value) => OnPropertyChanged(nameof(HasNoSelection));

    partial void OnIsLiveSelectedChanged(bool value) => OnPropertyChanged(nameof(IsNotLiveSelected));

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the guide.")]
    private partial void LogLoadFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to refresh the EPG.")]
    private partial void LogRefreshFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to play the selected channel.")]
    private partial void LogPlayFailed(Exception exception);
}
