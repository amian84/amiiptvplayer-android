namespace AmiIptvPlayer.Application.Configuration;

// Tema exportado: preset por nombre (no por número, para que el
// fichero siga valiendo si el enum cambia de orden) y hex
// personalizado si el preset es Custom.
public sealed record ExportedTheme(
    string Preset,
    string? CustomHex,
    bool IsDark);
