using System.Windows.Input;

namespace AmiIptvPlayer.App.ViewModels;

// Una pista elegible en las listas del OSD
// (pauta 51): audio o subtítulos del stream actual. El Id es
// opaco para la UI («grupo:pista» del reproductor nativo, o «off»
// para subtítulos desactivados) y la etiqueta va en español
// (idioma y, si el stream la trae, su descripción).
public sealed record PlayerTrackOption(string Id, string Label, bool IsSelected)
{
    public const string SubtitlesOffId = "off";

    // Marca de la pista elegida en la lista.
    public string SelectedGlyph => IsSelected ? "●" : "○";

    // Toque en la fila, puesto por PlayerOsdViewModel al cargar
    // las pistas: tocar la pista ya elegida también cierra la
    // lista (decisión de David en la revisión de la PR #10), y
    // eso no lo da la selección del CollectionView, que no
    // cambia al re-tocar la misma fila. El comando vive en el
    // item, como manda la regla de plantillas del repo.
    public ICommand? TapCommand { get; set; }
}
