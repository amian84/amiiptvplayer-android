namespace AmiIptvPlayer.Domain.Models;

public static class ThemePresets
{
    public const string DefaultHex = "#14B8A6";

    public static IReadOnlyList<ThemePresetDefinition> All { get; } =
    [
        new(ThemePreset.Teal, "Verde azulado", "#14B8A6"),
        new(ThemePreset.Blue, "Azul", "#3B82F6"),
        new(ThemePreset.Purple, "Morado", "#8B5CF6"),
        new(ThemePreset.Red, "Rojo", "#EF4444"),
        new(ThemePreset.Orange, "Naranja", "#F97316"),
        new(ThemePreset.Green, "Verde", "#22C55E"),
    ];

    public static string HexFor(ThemePreset preset) =>
        preset switch
        {
            ThemePreset.Teal => "#14B8A6",
            ThemePreset.Blue => "#3B82F6",
            ThemePreset.Purple => "#8B5CF6",
            ThemePreset.Red => "#EF4444",
            ThemePreset.Orange => "#F97316",
            ThemePreset.Green => "#22C55E",
            ThemePreset.Custom => DefaultHex,
            _ => DefaultHex,
        };
}
