namespace AmiIptvPlayer.Application.Ports;

public interface IFavouriteStore
{
    Task<IReadOnlyList<Uri>> GetAllAsync(CancellationToken cancellationToken);

    Task AddAsync(Uri streamUrl, CancellationToken cancellationToken);

    Task RemoveAsync(Uri streamUrl, CancellationToken cancellationToken);
}
