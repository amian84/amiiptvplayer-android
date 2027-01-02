namespace AmiIptvPlayer.App.Services;

// Sin plataforma (tests): compartir lanza (el llamante lo recoge
// y lo enseña en el estado) y elegir cuenta como cancelado.
public sealed class NullPlatformFileService : IPlatformFileService
{
    public static NullPlatformFileService Instance { get; } = new();

    public Task ShareFileAsync(string title, string path) =>
        throw new InvalidOperationException("Sharing is not available on this platform.");

    public Task<Stream?> PickFileAsync(string title) =>
        Task.FromResult<Stream?>(null);
}
