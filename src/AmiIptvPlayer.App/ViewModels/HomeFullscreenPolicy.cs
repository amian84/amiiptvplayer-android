namespace AmiIptvPlayer.App.ViewModels;

// Cuándo Inicio pone pantalla completa al pasar a horizontal
// (pauta 51 y decisión de David en la revisión de la PR #7):
// cuenta el tamaño, no la rotación real, así que también la
// pantalla dividida en horizontal pone pantalla completa. Solo
// si Inicio está visible, se vio en vertical en esta aparición
// (volver de pantalla completa aún en horizontal no reabre en
// bucle) y hay algo seleccionado.
public static class HomeFullscreenPolicy
{
    public static bool ShouldEnterFullscreen(
        double width,
        double height,
        bool pageVisible,
        bool seenPortraitWhileVisible,
        bool hasSelection) =>
        width > height
        && pageVisible
        && seenPortraitWhileVisible
        && hasSelection;
}
