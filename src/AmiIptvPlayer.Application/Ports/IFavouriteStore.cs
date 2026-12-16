namespace AmiIptvPlayer.Application.Ports;

public interface IFavouriteStore
{
    Task<IReadOnlyList<Uri>> GetAllAsync(CancellationToken cancellationToken);

    Task AddAsync(Uri streamUrl, CancellationToken cancellationToken);

    Task RemoveAsync(Uri streamUrl, CancellationToken cancellationToken);

    // Sustituye todos los favoritos de una vez (importar
    // configuración).
    Task ReplaceAllAsync(IReadOnlyList<Uri> streamUrls, CancellationToken cancellationToken);
}
