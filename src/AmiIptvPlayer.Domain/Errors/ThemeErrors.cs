namespace AmiIptvPlayer.Domain.Errors;

public static class ThemeErrors
{
    public static DomainError InvalidHex(string value) =>
        new("theme.invalid_hex", $"The colour '{value}' is not a valid #RRGGBB hex colour.");

    public static DomainError InvalidPreset =>
        new("theme.invalid_preset", "The stored theme preset is not a known preset.");
}
