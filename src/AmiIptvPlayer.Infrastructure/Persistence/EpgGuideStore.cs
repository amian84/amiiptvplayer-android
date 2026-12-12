using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Persistence;

public sealed class EpgGuideStore : IEpgGuideStore
{
    private readonly JsonFileStore<EpgGuideFile> _store;

    public EpgGuideStore(JsonFileStore<EpgGuideFile> store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public async Task<EpgGuide?> GetAsync(CancellationToken cancellationToken)
    {
        EpgGuideFile? file = await _store.ReadAsync(cancellationToken);
        if (file is null || file.Programmes.Count == 0)
        {
            return null;
        }

        var byChannel = file.Programmes
            .GroupBy(programme => programme.ChannelId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<EpgProgramme>)group.OrderBy(programme => programme.Start).ToList());

        return new EpgGuide(byChannel, file.LoadedAt, file.SourceHash, file.SourceHost);
    }

    public Task SaveAsync(EpgGuide guide, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(guide);
        var file = new EpgGuideFile(
            guide.ProgrammesByChannel.Values
                .SelectMany(programmes => programmes)
                .OrderBy(programme => programme.Start)
                .ToList(),
            guide.LoadedAt,
            guide.SourceHash,
            guide.SourceHost);
        return _store.WriteAsync(file, cancellationToken);
    }

    public Task ClearAsync(CancellationToken cancellationToken) =>
        _store.WriteAsync(new EpgGuideFile([], DateTimeOffset.MinValue), cancellationToken);
}
