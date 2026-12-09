using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

public sealed class ThemeStore : IThemeStore
{
    private readonly JsonFileStore<ThemeChoice> _store;

    public ThemeStore(JsonFileStore<ThemeChoice> store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public Task<ThemeChoice?> GetAsync(CancellationToken cancellationToken) =>
        _store.ReadAsync(cancellationToken);

    public Task SaveAsync(ThemeChoice choice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return _store.WriteAsync(choice, cancellationToken);
    }
}
