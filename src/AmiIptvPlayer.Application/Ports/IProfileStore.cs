namespace AmiIptvPlayer.Application.Ports;

public interface IProfileStore
{
    Task<string> GetDisplayNameAsync(CancellationToken cancellationToken);

    Task SaveDisplayNameAsync(string name, CancellationToken cancellationToken);
}
