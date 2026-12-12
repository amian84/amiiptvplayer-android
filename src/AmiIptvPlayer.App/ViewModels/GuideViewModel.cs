using System.Collections.ObjectModel;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Channels;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class GuideViewModel : ObservableObject
{
    private readonly ChannelsViewModel _channelsViewModel;
    private readonly IEpgService _epgService;
    private readonly PlayerViewModel _playerViewModel;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GuideViewModel> _logger;

    // Ajustes de visualización (pautas 42 y 40): agrupar los canales
    // repetidos y ocultar los grupos de adultos. Son opcionales para no
    // romper los constructores existentes: sin ellos se usan los valores
    // por defecto del ajuste (agrupar sí, ocultar adultos no). En la app
    // la DI los inyecta siempre (singletons registrados).
    private readonly IAppSettingsStore? _appSettingsStore;
    private readonly IChannelVariantPicker? _variantPicker;
    private bool _initialized;

    // Igual que en ChannelsViewModel: mientras se navega al reproductor,
    // un segundo toque se ignora para no apilar dos PlayerPage con dos
    // MediaElement sonando a la vez. Se libera en finally.
    private bool _navigatingToPlayer;

    // Reconstrucción de la parrilla (pauta 59): secuencia y contador
    // del spinner, como en ChannelsViewModel. Sin secuencia, dos
    // cambios de grupo seguidos reconstruían a la vez fuera del hilo
    // de UI y aplicaban las filas en cualquier orden sobre Rows.
    private int _buildSequence;
    private int _busyCount;

    public GuideViewModel(
        ChannelsViewModel channelsViewModel,
        IEpgService epgService,
        PlayerViewModel playerViewModel,
        TimeProvider timeProvider,
        ILogger<GuideViewModel> logger,
        IAppSettingsStore? appSettingsStore = null,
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
        _appSettingsStore = appSettingsStore;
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
            // Cede una vez para que el spinner se pinte aunque la guía
            // ya esté cacheada y la reconstrucción sea instantánea.
            await Task.Yield();
            await _channelsViewModel.InitializeAsync(cancellationToken);
            bool hideAdultContent = await GetHideAdultContentAsync(cancellationToken);
            GroupNames.Clear();
            foreach (string group in _channelsViewModel.GroupNames)
            {
                // Con el ajuste activado, el grupo de adultos no se
                // ofrece ni en el desplegable (pauta 42): ChannelsViewModel
                // ya lo quita de sus GroupNames, esto lo cubre además si
                // la lista de grupos llegara sin filtrar.
                if (hideAdultContent && AdultContentFilter.IsAdultGroup(group))
                {
                    continue;
                }

                GroupNames.Add(group);
            }

            if (!GroupNames.Contains(SelectedGroupName))
            {
                SelectedGroupName = ChannelsViewModel.AllGroupsLabel;
            }

            await BuildRowsAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "The guide could not be loaded.";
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
            Result<EpgGuide> result = await _epgService.RefreshAsync(cancellationToken);
            if (result.IsFailure)
            {
                StatusMessage = result.DomainError?.Message ?? "The EPG could not be refreshed.";
                return;
            }

            await BuildRowsAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "The EPG could not be refreshed.";
            LogRefreshFailed(ex);
        }
    }

    private async Task BuildRowsAsync(CancellationToken cancellationToken)
    {
        int sequence = ++_buildSequence;
        EpgGuide? guide = await _epgService.GetCachedGuideAsync(cancellationToken);
        if (sequence != _buildSequence)
        {
            return;
        }

        HasEpg = guide is not null;
        HasSelection = false;
        SelectedProgramme = null;
        SelectedProgrammeInfo = null;
        if (guide is null)
        {
            Rows.Clear();
            StatusMessage = "Sin EPG — configúrala en Ajustes.";
            return;
        }

        StatusMessage = null;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset windowStart = now.AddMinutes(-30);
        DateTimeOffset windowEnd = now.AddHours(4);
        bool groupChannels = await GetGroupChannelsAsync(cancellationToken);
        bool hideAdultContent = await GetHideAdultContentAsync(cancellationToken);

        // Pauta 59: construir la parrilla recorre todos los canales en
        // directo y sus programas; antes bloqueaba el hilo de UI al
        // entrar en la Guía o cambiar de grupo y el spinner no se
        // pintaba. El cálculo corre fuera del hilo de UI (Task.Run solo
        // para el cálculo CPU puro, sobre una copia de la lista) y las
        // filas se aplican a la colección observable al volver. Quien
        // llama ya activó IsBusy y cedió el hilo (LoadAsync /
        // RebuildRowsWithSpinnerAsync).
        var snapshot = _channelsViewModel.AllChannels.ToList();
        string selectedGroupName = SelectedGroupName;
        List<GuideRow> rows = await Task.Run(() => BuildRows(
            snapshot,
            guide,
            selectedGroupName,
            groupChannels,
            hideAdultContent,
            windowStart,
            windowEnd,
            now));

        if (sequence != _buildSequence)
        {
            return;
        }

        Rows.Clear();
        foreach (GuideRow row in rows)
        {
            Rows.Add(row);
        }

        if (Rows.Count == 0)
        {
            StatusMessage = "EPG no disponible para estos canales.";
        }
    }

    private List<GuideRow> BuildRows(
        List<ChannelItemViewModel> allChannels,
        EpgGuide guide,
        string selectedGroupName,
        bool groupChannels,
        bool hideAdultContent,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        DateTimeOffset now)
    {
        IEnumerable<ChannelItemViewModel> channels = allChannels
            .Where(item => item.Channel.Kind is ContentKind.Live);
        if (selectedGroupName != ChannelsViewModel.AllGroupsLabel)
        {
            channels = channels.Where(item => item.Group == selectedGroupName);
        }

        // Con el ajuste activado, los canales de grupos de adultos no
        // salen en la parrilla (pauta 42, mismo filtro que en Canales).
        if (hideAdultContent)
        {
            channels = channels.Where(item => !AdultContentFilter.IsAdultGroup(item.Group));
        }

        // La Guía agrupa los canales repetidos con la misma lógica que
        // Canales (pauta 42): «La 1 HD 1080» y «La 1 HD» son una sola
        // fila, con el representante y sus variantes para el popup.
        List<ChannelItemViewModel> display = groupChannels
            ? GroupItems(channels.ToList())
            : UngroupItems(channels.ToList());

        var rows = new List<GuideRow>();
        foreach (ChannelItemViewModel channel in display)
        {
            var programmes = _channelsViewModel.FindProgrammesFor(guide, channel.Channel)
                .Where(programme => programme.End > windowStart && programme.Start < windowEnd)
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

        return rows;
    }

    // Agrupar los canales repetidos (Ajustes, por defecto true). Sin
    // almacén de ajustes se usa el valor por defecto.
    private async Task<bool> GetGroupChannelsAsync(CancellationToken cancellationToken) =>
        _appSettingsStore is null
            ? IAppSettingsStore.DefaultGroupChannels
            : await _appSettingsStore.GetGroupChannelsAsync(cancellationToken);

    // Ocultar los grupos de contenido para adultos (Ajustes, por defecto
    // DESACTIVADO: con el ajuste apagado se ve todo como ahora).
    private async Task<bool> GetHideAdultContentAsync(CancellationToken cancellationToken) =>
        _appSettingsStore is null
            ? IAppSettingsStore.DefaultHideAdultContent
            : await _appSettingsStore.GetHideAdultContentAsync(cancellationToken);

    // Un elemento por grupo de canales repetidos, igual que en Canales
    // (ChannelsViewModel.GroupItems): el representante es la primera
    // variante y guarda todas las variantes para el popup; las demás
    // variantes no salen como filas propias.
    private static List<ChannelItemViewModel> GroupItems(List<ChannelItemViewModel> items)
    {
        var groups = new Dictionary<string, List<ChannelItemViewModel>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (ChannelItemViewModel item in items)
        {
            string key = ChannelGrouping.GroupKey(item.Channel);
            if (!groups.TryGetValue(key, out List<ChannelItemViewModel>? group))
            {
                group = [];
                groups[key] = group;
                order.Add(key);
            }

            group.Add(item);
        }

        var representatives = new List<ChannelItemViewModel>(order.Count);
        foreach (string key in order)
        {
            List<ChannelItemViewModel> group = groups[key];
            ChannelItemViewModel representative = group[0];
            representative.Variants = group.Count > 1 ? group : null;
            for (int i = 1; i < group.Count; i++)
            {
                group[i].Variants = null;
            }

            representatives.Add(representative);
        }

        return representatives;
    }

    // Sin agrupación, todos los canales sueltos y sin variantes
    // pendientes de una agrupación anterior.
    private static List<ChannelItemViewModel> UngroupItems(List<ChannelItemViewModel> items)
    {
        foreach (ChannelItemViewModel item in items)
        {
            item.Variants = null;
        }

        return items;
    }

    [RelayCommand]
    private void SelectProgramme(GuideProgrammeItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        // Un error de reproducción anterior se limpia al elegir otro
        // programa (pauta 37): no se queda pegado en la Guía.
        if (StatusMessage == PlayerViewModel.PlaybackErrorMessage)
        {
            StatusMessage = null;
        }

        SelectedProgramme = item;
        SelectedChannelTitle = item.Channel.Title;
        IsLiveSelected = item.IsLive;
        HasSelection = true;
        string time = item.TimeRange;
        string category = string.IsNullOrWhiteSpace(item.Programme.Category) ? string.Empty : $"\nGénero: {item.Programme.Category}";
        string description = string.IsNullOrWhiteSpace(item.Programme.Description) ? string.Empty : $"\n\n{item.Programme.Description}";
        SelectedProgrammeInfo = $"{item.Title}\nHora: {time}{category}{description}";
    }

    // Solo se puede reproducir lo que se está emitiendo ahora, no a futuro.
    [RelayCommand]
    private async Task PlaySelectedAsync(CancellationToken cancellationToken)
    {
        if (SelectedProgramme is not { IsLive: true })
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
            // Si el canal está agrupado, sale el popup para elegir la
            // variante, igual que en Canales (pauta 43). Si el usuario
            // cancela, no se reproduce nada ni se navega.
            ChannelItemViewModel? toPlay = await ResolveVariantAsync(SelectedProgramme.Channel, cancellationToken);
            if (toPlay is null)
            {
                return;
            }

            // La reproducción pasa por el PlayerViewModel y, con él, por
            // el PlaybackCoordinator singleton (pauta 45): es el mismo
            // reproductor único que usa Canales e Inicio, nunca uno
            // aparte para la Guía.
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

    // Con más de una variante, el usuario elige cuál reproducir; con una
    // sola, se reproduce directo sin popup; si cancela, no se reproduce.
    // Sin selector (p. ej. en tests sin inyección) se reproduce el
    // representante directamente.
    private async Task<ChannelItemViewModel?> ResolveVariantAsync(ChannelItemViewModel channel, CancellationToken cancellationToken)
    {
        if (channel.Variants is not { Count: > 1 } variants)
        {
            return channel;
        }

        if (_variantPicker is null)
        {
            return channel;
        }

        var variantChannels = variants
            .Select(item => item.Channel)
            .ToList();
        Channel? chosen = await _variantPicker.PickVariantAsync(variantChannels, cancellationToken);
        return chosen is null ? null : variants.First(item => item.Channel == chosen);
    }

    // Cambio de grupo: la parrilla se reconstruye con spinner (pauta
    // 31). Antes se lanzaba sin IsBusy y la UI se quedaba quieta mientras
    // se filtraban los canales y sus programas.
    private async Task RebuildRowsWithSpinnerAsync(CancellationToken cancellationToken)
    {
        BeginBusy();
        try
        {
            // Cede una vez para que el spinner se pinte antes del trabajo
            // pesado, igual que en LoadAsync.
            await Task.Yield();
            await BuildRowsAsync(cancellationToken);
        }
        finally
        {
            EndBusy();
        }
    }

    // Spinner con contador, como en ChannelsViewModel: la carga y una
    // reconstrucción por cambio de grupo pueden solaparse.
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
        if (!_initialized)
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
