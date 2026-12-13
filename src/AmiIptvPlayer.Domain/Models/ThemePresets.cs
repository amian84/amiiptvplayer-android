namespace AmiIptvPlayer.Domain.Models;

public static class ThemePresets
{
    public const string DefaultHex = "#0F766E";

    public static IReadOnlyList<ThemePresetDefinition> All { get; } =
    [
        new(ThemePreset.Teal, "Verde azulado", "#0F766E"),
        new(ThemePreset.Blue, "Azul", "#3B82F6"),
        new(ThemePreset.Purple, "Morado", "#8B5CF6"),
        new(ThemePreset.Red, "Rojo", "#EF4444"),
        new(ThemePreset.Orange, "Naranja", "#F97316"),
        new(ThemePreset.Green, "Verde", "#22C55E"),
    ];

    public static string HexFor(ThemePreset preset) =>
        preset switch
        {
            ThemePreset.Teal => "#0F766E",
            ThemePreset.Blue => "#3B82F6",
            ThemePreset.Purple => "#8B5CF6",
            ThemePreset.Red => "#EF4444",
            ThemePreset.Orange => "#F97316",
            ThemePreset.Green => "#22C55E",
            ThemePreset.Custom => DefaultHex,
            _ => DefaultHex,
        };
}
