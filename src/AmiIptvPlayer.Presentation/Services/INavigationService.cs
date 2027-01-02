namespace AmiIptvPlayer.App.Services;

// Navegación y diálogos de la plataforma, por nombre de ruta
// (nunca por tipo de página): cada app (móvil, TV) lo implementa
// con su navegación. ConfirmAsync sin navegación disponible
// sigue adelante (true), como hacía el diálogo cuando no había
// Shell; DisplayAlertAsync sin navegación lanza, como hacía el
// acceso directo al Shell, y el llamante lo recoge.
public interface INavigationService
{
    string? CurrentPageName { get; }

    Task GoToAsync(string route);

    Task<bool> ConfirmAsync(string title, string message, string accept, string cancel);

    Task<bool> DisplayAlertAsync(string title, string message, string accept, string cancel);
}
