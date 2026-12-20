namespace AmiIptvPlayer.App.ViewModels;

// Una pista elegible en la rueda de configuración del OSD
// (pauta 51): audio o subtítulos del stream actual. El Id es
// opaco para la UI («grupo:pista» del reproductor nativo, o «off»
// para subtítulos desactivados) y la etiqueta va en español
// (idioma y, si el stream la trae, su descripción).
public sealed record PlayerTrackOption(string Id, string Label, bool IsSelected)
{
    public const string SubtitlesOffId = "off";

    // Marca de la pista elegida en la lista de la rueda.
    public string SelectedGlyph => IsSelected ? "●" : "○";
}
