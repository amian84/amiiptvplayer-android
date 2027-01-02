namespace AmiIptvPlayer.App.Services;

// Navegación y diálogos sobre el Shell de MAUI, con el mismo
// comportamiento que tenían los ViewModels accediendo directos:
// confirmar sin Shell sigue adelante y alertar sin Shell lanza.
public sealed class ShellNavigationService : INavigationService
{
    public string? CurrentPageName => Shell.Current?.CurrentPage?.GetType().Name;

    public async Task GoToAsync(string route)
    {
        Shell shell = Shell.Current
            ?? throw new InvalidOperationException("The player needs an active Shell.");
        await shell.GoToAsync(route);
    }

    public async Task<bool> ConfirmAsync(string title, string message, string accept, string cancel) =>
        Shell.Current is null
        || await Shell.Current.DisplayAlertAsync(title, message, accept, cancel);

    public async Task<bool> DisplayAlertAsync(string title, string message, string accept, string cancel) =>
        await Shell.Current.DisplayAlertAsync(title, message, accept, cancel);
}
