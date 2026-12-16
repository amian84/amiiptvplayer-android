namespace AmiIptvPlayer.Application.Ports;

public interface IHistoryStore
{
    Task<IReadOnlyList<Uri>> GetRecentAsync(CancellationToken cancellationToken);

    Task AddAsync(Uri streamUrl, CancellationToken cancellationToken);

    Task ClearAsync(CancellationToken cancellationToken);

    // Sustituye todo el historial de una vez (importar
    // configuración), en el orden dado (más reciente primero).
    Task ReplaceAllAsync(IReadOnlyList<Uri> streamUrls, CancellationToken cancellationToken);
}
