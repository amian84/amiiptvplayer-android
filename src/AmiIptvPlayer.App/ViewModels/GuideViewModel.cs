using System.Collections.ObjectModel;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Ports;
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
    private bool _initialized;

    // Igual que en ChannelsViewModel: mientras se navega al reproductor,
    // un segundo toque se ignora para no apilar dos PlayerPage con dos
    // MediaElement sonando a la vez. Se libera en finally.
    private bool _navigatingToPlayer;

    public GuideViewModel(
        ChannelsViewModel channelsViewModel,
        IEpgService epgService,
        PlayerViewModel playerViewModel,
        TimeProvider timeProvider,
        ILogger<GuideViewModel> logger)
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
        IsBusy = true;
        StatusMessage = "Cargando guía…";
        try
        {
            // Cede una vez para que el spinner se pinte aunque la guía
            // ya esté cacheada y la reconstrucción sea instantánea.
            await Task.Yield();
            await _channelsViewModel.InitializeAsync(cancellationToken);
            GroupNames.Clear();
            foreach (string group in _channelsViewModel.GroupNames)
            {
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
            IsBusy = false;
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
        EpgGuide? guide = await _epgService.GetCachedGuideAsync(cancellationToken);
        HasEpg = guide is not null;
        Rows.Clear();
        HasSelection = false;
        SelectedProgramme = null;
        SelectedProgrammeInfo = null;
        if (guide is null)
        {
            StatusMessage = "Sin EPG — configúrala en Ajustes.";
            return;
        }

        StatusMessage = null;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset windowStart = now.AddMinutes(-30);
        DateTimeOffset windowEnd = now.AddHours(4);
        IEnumerable<ChannelItemViewModel> channels = _channelsViewModel.AllChannels
            .Where(item => item.Channel.Kind is ContentKind.Live);
        if (SelectedGroupName != ChannelsViewModel.AllGroupsLabel)
        {
            channels = channels.Where(item => item.Group == SelectedGroupName);
        }

        foreach (ChannelItemViewModel channel in channels)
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
            Rows.Add(new GuideRow(channel, items));
        }

        if (Rows.Count == 0)
        {
            StatusMessage = "EPG no disponible para estos canales.";
        }
    }

    [RelayCommand]
    private void SelectProgramme(GuideProgrammeItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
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
            ChannelItemViewModel channel = SelectedProgramme.Channel;
            await _playerViewModel.PlayChannelAsync(channel, cancellationToken);
            await Shell.Current.GoToAsync("PlayerPage");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusMessage = "The channel could not be played.";
            LogPlayFailed(ex);
        }
        finally
        {
            _navigatingToPlayer = false;
        }
    }

    // Cambio de grupo: la parrilla se reconstruye con spinner (pauta
    // 31). Antes se lanzaba sin IsBusy y la UI se quedaba quieta mientras
    // se filtraban los canales y sus programas.
    private async Task RebuildRowsWithSpinnerAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            // Cede una vez para que el spinner se pinte antes del trabajo
            // pesado, igual que en LoadAsync.
            await Task.Yield();
            await BuildRowsAsync(cancellationToken);
        }
        finally
        {
            IsBusy = false;
        }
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
