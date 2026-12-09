namespace AmiIptvPlayer.Domain.Errors;

public static class ThemeErrors
{
    public static DomainError InvalidHex(string value) =>
        new("theme.invalid_hex", $"The colour '{value}' is not a valid #RRGGBB hex colour.");

    public static DomainError UnknownPreset(string value) =>
        new("theme.unknown_preset", $"The theme preset '{value}' is not known.");
}
