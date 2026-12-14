using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Persistence;

public sealed class EpgDiagnosticsFileStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "AmiIptvPlayerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private string PathFor(string fileName) => Path.Combine(_directory, fileName);

    [Fact]
    public async Task Should_ReturnNull_When_NoReportHasBeenSaved()
    {
        var store = new EpgDiagnosticsFileStore(PathFor("epg-diagnostics.txt"));

        (await store.ExistsAsync(CancellationToken.None)).Should().BeFalse();
        (await store.ReadAsync(CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Should_RoundTripReport_When_ReportIsSaved()
    {
        var store = new EpgDiagnosticsFileStore(PathFor("epg-diagnostics.txt"));

        await store.SaveAsync("Registro EPG\nCon match: 1", CancellationToken.None);

        (await store.ExistsAsync(CancellationToken.None)).Should().BeTrue();
        (await store.ReadAsync(CancellationToken.None)).Should().Be("Registro EPG\nCon match: 1");
    }

    [Fact]
    public async Task Should_TruncateReport_When_ReportExceedsMaxLength()
    {
        var store = new EpgDiagnosticsFileStore(PathFor("epg-diagnostics.txt"));

        await store.SaveAsync(new string('x', EpgDiagnosticsFileStore.MaxReportLength + 100), CancellationToken.None);

        (await store.ReadAsync(CancellationToken.None))?.Length.Should().Be(EpgDiagnosticsFileStore.MaxReportLength);
    }
}
