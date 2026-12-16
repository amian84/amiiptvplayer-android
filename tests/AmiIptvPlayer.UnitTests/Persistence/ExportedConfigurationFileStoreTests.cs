using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Persistence;

public sealed class ExportedConfigurationFileStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "AmiIptvPlayerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private string ExportPath() => Path.Combine(_directory, ExportedConfigurationFileStore.FileName);

    [Fact]
    public async Task Should_DeleteExportedFile_When_ItExists()
    {
        var store = new ExportedConfigurationFileStore(ExportPath());
        await store.SaveAsync("{\"version\":1}", CancellationToken.None);
        File.Exists(ExportPath()).Should().BeTrue();

        await store.DeleteAsync(CancellationToken.None);

        File.Exists(ExportPath()).Should().BeFalse();
    }

    [Fact]
    public async Task Should_NotFail_When_ExportedFileDoesNotExist()
    {
        var store = new ExportedConfigurationFileStore(ExportPath());

        Func<Task> delete = () => store.DeleteAsync(CancellationToken.None);

        await delete.Should().NotThrowAsync();
        File.Exists(ExportPath()).Should().BeFalse();
    }

    [Fact]
    public async Task Should_NotPropagateIoFailure_When_ExportPathIsADirectory()
    {
        // Un directorio con el nombre del fichero hace que File.Delete
        // lance UnauthorizedAccessException: el borrado es best-effort
        // y no debe romper ni el arranque ni Ajustes.
        Directory.CreateDirectory(ExportPath());
        var store = new ExportedConfigurationFileStore(ExportPath());

        Func<Task> delete = () => store.DeleteAsync(CancellationToken.None);

        await delete.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Should_WriteJsonToExportPath_When_Saved()
    {
        var store = new ExportedConfigurationFileStore(ExportPath());

        await store.SaveAsync("{\"version\":1}", CancellationToken.None);

        store.FilePath.Should().Be(ExportPath());
        (await File.ReadAllTextAsync(ExportPath(), TestContext.Current.CancellationToken)).Should().Be("{\"version\":1}");
    }
}
