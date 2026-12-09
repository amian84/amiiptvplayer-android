namespace AmiIptvPlayer.Domain.Models;

public sealed record ThemePresetDefinition(
    ThemePreset Preset,
    string DisplayName,
    string Hex);
