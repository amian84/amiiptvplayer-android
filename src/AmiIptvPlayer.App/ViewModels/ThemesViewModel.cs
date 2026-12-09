using System.Collections.ObjectModel;
using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Application.Themes;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class ThemesViewModel : ObservableObject
{
    private readonly ThemeService _themeService;
    private readonly ILogger<ThemesViewModel> _logger;
    private bool _syncingPresetSelection;

    public ThemesViewModel(ThemeService themeService, ILogger<ThemesViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(logger);
        _themeService = themeService;
        _logger = logger;
    }

    public ObservableCollection<ThemePresetDefinition> Presets { get; } = new(ThemePresets.All);

    [ObservableProperty]
    private ThemePreset _selectedPreset = ThemePreset.Teal;

    [ObservableProperty]
    private string _customHex = string.Empty;

    [ObservableProperty]
    private bool _isDark = true;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string _previewAccentHex = ThemePresets.DefaultHex;

    [ObservableProperty]
    private ThemePresetDefinition? _selectedPresetDefinition;

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            Result<ThemeChoice> result = await _themeService.GetCurrentAsync(cancellationToken);
            if (result.IsFailure || result.Value is null)
            {
                ErrorMessage = result.DomainError?.Message ?? "The theme could not be loaded.";
                return;
            }

            ThemeChoice current = result.Value;
            SelectedPreset = current.Preset;
            CustomHex = current.CustomHex ?? string.Empty;
            IsDark = current.IsDark;
            PreviewAccentHex = current.AccentHex;
            SyncSelectedPresetDefinition(current);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The theme could not be loaded.";
            LogLoadFailed(ex);
        }
    }

    private async Task SelectPresetAsync(ThemePresetDefinition preset, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preset);
        SelectedPreset = preset.Preset;
        PreviewAccentHex = preset.Hex;
        await ApplyAsync(new ThemeChoice(preset.Preset, null, IsDark), cancellationToken);
    }

    [RelayCommand]
    private async Task ApplyCustomAsync(CancellationToken cancellationToken) =>
        await ApplyAsync(new ThemeChoice(ThemePreset.Custom, CustomHex, IsDark), cancellationToken);

    partial void OnSelectedPresetDefinitionChanged(ThemePresetDefinition? value)
    {
        if (value is null || _syncingPresetSelection)
        {
            return;
        }

        SelectedPresetDefinition = null;
        _ = SafeFireAndForget.RunAsync(
            SelectPresetAsync(value, CancellationToken.None),
            _logger,
            _ => ErrorMessage = "The theme could not be applied.");
    }

    [RelayCommand]
    private async Task ApplyModeAsync(CancellationToken cancellationToken)
    {
        string? customHex = SelectedPreset is ThemePreset.Custom ? CustomHex : null;
        await ApplyAsync(new ThemeChoice(SelectedPreset, customHex, IsDark), cancellationToken);
    }

    [RelayCommand]
    private async Task ResetAsync(CancellationToken cancellationToken)
    {
        try
        {
            Result<ThemeChoice> result = await _themeService.ResetAsync(cancellationToken);
            if (result.IsFailure || result.Value is null)
            {
                ErrorMessage = result.DomainError?.Message ?? "The theme could not be reset.";
                return;
            }

            ThemeChoice current = result.Value;
            SelectedPreset = current.Preset;
            CustomHex = string.Empty;
            IsDark = current.IsDark;
            PreviewAccentHex = current.AccentHex;
            ErrorMessage = null;
            SyncSelectedPresetDefinition(current);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The theme could not be reset.";
            LogResetFailed(ex);
        }
    }

    private async Task ApplyAsync(ThemeChoice choice, CancellationToken cancellationToken)
    {
        try
        {
            Result<ThemeChoice> result = await _themeService.ApplyAsync(choice, cancellationToken);
            if (result.IsFailure || result.Value is null)
            {
                ErrorMessage = result.DomainError?.Message ?? "The theme could not be applied.";
                return;
            }

            PreviewAccentHex = result.Value.AccentHex;
            ErrorMessage = null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "The theme could not be applied.";
            LogApplyFailed(ex);
        }
    }

    // Shows the stored preset as selected without re-applying the theme:
    // the flag keeps OnSelectedPresetDefinitionChanged from firing a save.
    private void SyncSelectedPresetDefinition(ThemeChoice current)
    {
        _syncingPresetSelection = true;
        try
        {
            SelectedPresetDefinition = Presets.FirstOrDefault(p => p.Preset == current.Preset);
        }
        finally
        {
            _syncingPresetSelection = false;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed to load the current theme.")]
    private partial void LogLoadFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Failed to reset the theme.")]
    private partial void LogResetFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Failed to apply the theme.")]
    private partial void LogApplyFailed(Exception exception);
}
