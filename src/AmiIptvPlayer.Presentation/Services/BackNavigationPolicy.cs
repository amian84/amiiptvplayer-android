namespace AmiIptvPlayer.App.Services;

// Qué hace el botón atrás de Android (pauta de David, 2026-12-14):
// desde cualquier sección se vuelve a Inicio; desde Inicio se pide
// confirmación antes de salir. Las páginas apiladas (fichas,
// reproductor, añadir lista…) conservan el atrás normal de Shell,
// que vuelve a la página anterior, y con el menú lateral abierto el
// atrás solo lo cierra.
public enum BackNavigationAction
{
    Default,
    GoHome,
    ConfirmExit,
}

public static class BackNavigationPolicy
{
    public const string HomeRoute = "//HomePage";

    public static BackNavigationAction Decide(
        string? currentRoute,
        int navigationStackCount,
        bool flyoutPresented)
    {
        if (flyoutPresented || navigationStackCount > 1)
        {
            return BackNavigationAction.Default;
        }

        return IsHomeRoute(currentRoute)
            ? BackNavigationAction.ConfirmExit
            : BackNavigationAction.GoHome;
    }

    private static bool IsHomeRoute(string? route) =>
        route is not null
        && route.Contains("HomePage", StringComparison.Ordinal);
}
