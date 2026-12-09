namespace AmiIptvPlayer.Domain.Models;

public sealed record ThemeChoice(
    ThemePreset Preset,
    string? CustomHex,
    bool IsDark)
{
    public static ThemeChoice Default { get; } = new(ThemePreset.Teal, null, true);

    public string AccentHex =>
        Preset is ThemePreset.Custom
            ? CustomHex ?? ThemePresets.DefaultHex
            : ThemePresets.HexFor(Preset);
}
