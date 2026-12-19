namespace AmiIptvPlayer.App.ViewModels;

// Cuándo se aplican los idiomas por defecto de Ajustes (pauta 51
// y decisión de David en la revisión de la PR #7): cambiar
// idioma o subtítulos vale solo para esa reproducción; al pasar
// a otra película o canal se cogen los valores por defecto. Por
// eso un cambio de la preferencia en Ajustes no se reaplica a la
// fuente ya cargada (desharía la elección manual de la rueda o
// cambiaría lo que se está viendo en pausa): se aplica al cargar
// la siguiente fuente, limpiando los overrides manuales.
public static class TrackPreferencePolicy
{
    // La preferencia cambió en Ajustes: solo se aplica ya si aún
    // no hay fuente cargada; con fuente cargada espera a la
    // siguiente.
    public static bool ShouldApplySettingsChange(bool hasLoadedSource) =>
        !hasLoadedSource;
}
