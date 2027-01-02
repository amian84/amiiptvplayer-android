namespace AmiIptvPlayer.App.Services;

// Sin plataforma (tests): confirmar sigue, navegar y alertar
// lanzan igual que sin Shell.
public sealed class NullNavigationService : INavigationService
{
    public static NullNavigationService Instance { get; } = new();

    public string? CurrentPageName => null;

    public Task GoToAsync(string route) =>
        throw new InvalidOperationException("The player needs an active Shell.");

    public Task<bool> ConfirmAsync(string title, string message, string accept, string cancel) =>
        Task.FromResult(true);

    public Task<bool> DisplayAlertAsync(string title, string message, string accept, string cancel) =>
        throw new InvalidOperationException("The player needs an active Shell.");
}
