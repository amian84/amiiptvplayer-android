using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

public interface IThemeApplier
{
    Task ApplyAsync(ThemeChoice choice, CancellationToken cancellationToken);
}
