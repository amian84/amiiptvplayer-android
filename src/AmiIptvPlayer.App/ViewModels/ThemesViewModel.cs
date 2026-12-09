using System.Collections.ObjectModel;
using AmiIptvPlayer.Application.Themes;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmiIptvPlayer.App.ViewModels;

public sealed partial class ThemesViewModel : ObservableObject
{
    private readonly ThemeService _themeService;

    public ThemesViewModel(ThemeService themeService)
    {
        ArgumentNullException.ThrowIfNull(themeService);
        _themeService = themeService;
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
        if (value is null)
        {
            return;
        }

        SelectedPresetDefinition = null;
        _ = SelectPresetAsync(value, CancellationToken.None);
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
    }

    private async Task ApplyAsync(ThemeChoice choice, CancellationToken cancellationToken)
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
}
