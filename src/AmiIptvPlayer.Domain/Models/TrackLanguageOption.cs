namespace AmiIptvPlayer.Domain.Models;

// Opción de idioma de pista para Ajustes y el OSD (pauta 51): el
// código es el ISO 639 que entiende Media3 en
// TrackSelectionParameters (preferredAudioLanguage /
// preferredTextLanguage) y la etiqueta es lo que ve el usuario, en
// español. «off» es el valor especial de subtítulos desactivados.
public sealed record TrackLanguageOption(string Code, string Label)
{
    // El Picker de Ajustes enseña la etiqueta en español.
    public override string ToString() => Label;
}
