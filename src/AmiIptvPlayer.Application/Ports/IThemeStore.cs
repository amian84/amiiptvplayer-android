using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

public interface IThemeStore
{
    Task<ThemeChoice?> GetAsync(CancellationToken cancellationToken);

    Task SaveAsync(ThemeChoice choice, CancellationToken cancellationToken);
}
