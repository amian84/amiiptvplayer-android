namespace AmiIptvPlayer.Domain.Models;

// Idiomas de pista que ofrece Ajustes (pauta 51): audio preferido
// (español por defecto) y subtítulos preferidos (desactivados por
// defecto). La lista es corta a propósito: los idiomas que traen
// las listas de David; el OSD permite elegir cualquier pista
// concreta del stream aunque su idioma no esté aquí.
public static class TrackLanguages
{
    public const string SubtitlesOffCode = "off";

    public const string DefaultAudioCode = "es";

    public static IReadOnlyList<TrackLanguageOption> AudioOptions { get; } =
    [
        new("es", "Español"),
        new("en", "Inglés"),
        new("ca", "Catalán"),
        new("eu", "Euskera"),
        new("gl", "Gallego"),
        new("fr", "Francés"),
        new("de", "Alemán"),
        new("it", "Italiano"),
        new("pt", "Portugués"),
    ];

    public static IReadOnlyList<TrackLanguageOption> SubtitleOptions { get; } =
    [
        new(SubtitlesOffCode, "Desactivados"),
        .. AudioOptions,
    ];

    // Código guardado (preferencias o fichero importado) a código
    // válido: un valor desconocido, vacío o de una versión anterior
    // cae al defecto, nunca a un idioma imposible.
    public static string NormalizeAudioCode(string? code) =>
        Normalize(code, AudioOptions, DefaultAudioCode);

    public static string NormalizeSubtitleCode(string? code) =>
        Normalize(code, SubtitleOptions, SubtitlesOffCode);

    public static TrackLanguageOption AudioOptionFor(string? code)
    {
        string normalized = NormalizeAudioCode(code);
        return AudioOptions.First(option => option.Code == normalized);
    }

    public static TrackLanguageOption SubtitleOptionFor(string? code)
    {
        string normalized = NormalizeSubtitleCode(code);
        return SubtitleOptions.First(option => option.Code == normalized);
    }

    // Etiqueta en español de un código de pista del stream (p. ej.
    // «es», «spa», «en-US»): si no se conoce, se enseña el código
    // tal cual, mejor que inventar un idioma.
    public static string LabelForTrackLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return "Sin idioma";
        }

        string code = CanonicalCode(language);
        TrackLanguageOption? known = AudioOptions.FirstOrDefault(option => option.Code == code);
        return known?.Label ?? language.Trim();
    }

    // Código canónico de un idioma tal como puede venir guardado
    // o en una pista: minúsculas, sin región («es-ES» → «es») y
    // con los alias de tres letras resueltos («spa» → «es»,
    // «eng» → «en»). Lo comparten la etiqueta de pista y la
    // normalización de preferencias, para que un «spa» guardado
    // no caiga al defecto como si fuera desconocido.
    private static string CanonicalCode(string code)
    {
        string canonical = code.Trim().ToLowerInvariant();
        int separator = canonical.IndexOfAny(['-', '_']);
        if (separator > 0)
        {
            canonical = canonical[..separator];
        }

        return canonical switch
        {
            "spa" or "esp" => "es",
            "eng" => "en",
            "cat" => "ca",
            "eus" or "baq" => "eu",
            "glg" => "gl",
            "fra" or "fre" => "fr",
            "deu" or "ger" => "de",
            "ita" => "it",
            "por" => "pt",
            _ => canonical,
        };
    }

    private static string Normalize(
        string? code,
        IReadOnlyList<TrackLanguageOption> options,
        string defaultCode)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return defaultCode;
        }

        string canonical = CanonicalCode(code);
        return options.Any(option => option.Code == canonical) ? canonical : defaultCode;
    }
}
