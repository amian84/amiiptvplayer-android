using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Epg;

// Pauta 69: la copia local de la guía es por lista guardada, para que
// cambiar de lista activa use la guía de esa lista sin redescargar ni
// mezclar guías. La guía única anterior (epg.json) queda como legacy
// para que el servicio la aproveche si es de la fuente de la lista.
public sealed class EpgGuideStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "AmiIptvPlayerTests", Guid.NewGuid().ToString("N"));

    private static readonly DateTimeOffset LoadedAt = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private EpgGuideStore CreateStore() =>
        new(_directory, new JsonFileStore<EpgGuideFile>(Path.Combine(_directory, "epg.json")));

    private static EpgGuide Guide(string channelId, string title) =>
        new(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                [channelId] =
                [
                    new EpgProgramme(channelId, title, LoadedAt, LoadedAt.AddHours(1), null, null, null),
                ],
            },
            LoadedAt,
            "hash-fuente",
            "servidor.example.test");

    [Fact]
    public async Task Should_ReturnSavedGuideWithSource_When_GuideWasSavedForThePlaylist()
    {
        EpgGuideStore store = CreateStore();

        await store.SaveAsync("playlist-1", Guide("news.one", "Evening News"), CancellationToken.None);

        EpgGuide? loaded = await store.GetAsync("playlist-1", CancellationToken.None);
        loaded.Should().NotBeNull();
        loaded!.LoadedAt.Should().Be(LoadedAt);
        loaded.SourceHash.Should().Be("hash-fuente");
        loaded.SourceHost.Should().Be("servidor.example.test");
        loaded.GetProgrammes("news.one").Should().ContainSingle(programme => programme.Title == "Evening News");
    }

    // Pauta 69: la guía de una lista no es la de otra.
    [Fact]
    public async Task Should_KeepAGuidePerPlaylist_When_TwoPlaylistsSaveGuides()
    {
        EpgGuideStore store = CreateStore();
        await store.SaveAsync("playlist-1", Guide("news.one", "Evening News"), CancellationToken.None);
        await store.SaveAsync("playlist-2", Guide("sport.one", "Match"), CancellationToken.None);

        (await store.GetAsync("playlist-1", CancellationToken.None))!
            .GetProgrammes("news.one").Should().ContainSingle();
        (await store.GetAsync("playlist-1", CancellationToken.None))!
            .GetProgrammes("sport.one").Should().BeEmpty();
        (await store.GetAsync("playlist-2", CancellationToken.None))!
            .GetProgrammes("sport.one").Should().ContainSingle();
        (await store.GetAsync("playlist-3", CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Should_DeleteOnlyItsGuide_When_PlaylistGuideIsDeleted()
    {
        EpgGuideStore store = CreateStore();
        await store.SaveAsync("playlist-1", Guide("news.one", "Evening News"), CancellationToken.None);
        await store.SaveAsync("playlist-2", Guide("sport.one", "Match"), CancellationToken.None);

        await store.DeleteAsync("playlist-1", CancellationToken.None);

        (await store.GetAsync("playlist-1", CancellationToken.None)).Should().BeNull();
        (await store.GetAsync("playlist-2", CancellationToken.None)).Should().NotBeNull();
    }

    // Ficheros de antes de la pauta 60, sin identidad de fuente: se
    // siguen leyendo como legacy y la guía se vuelve a descargar de la
    // fuente actual porque su hash es null.
    [Fact]
    public async Task Should_LoadLegacyGuide_When_FileHasNoSource()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            Path.Combine(_directory, "epg.json"),
            """{"Programmes":[{"ChannelId":"news.one","Title":"Evening News","Start":"2026-12-09T20:00:00+00:00","End":"2026-12-09T21:00:00+00:00","Description":null,"Category":null,"IconUrl":null}],"LoadedAt":"2026-12-09T20:00:00+00:00"}""",
            TestContext.Current.CancellationToken);
        EpgGuideStore store = CreateStore();

        EpgGuide? legacy = await store.GetLegacyAsync(CancellationToken.None);

        legacy.Should().NotBeNull();
        legacy!.SourceHash.Should().BeNull();
        legacy.SourceHost.Should().BeNull();
        (await store.GetAsync("playlist-1", CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Should_ClearLegacyGuide_When_LegacyIsCleared()
    {
        Directory.CreateDirectory(_directory);
        var legacyFile = new JsonFileStore<EpgGuideFile>(Path.Combine(_directory, "epg.json"));
        await legacyFile.WriteAsync(
            new EpgGuideFile(
                [new EpgProgramme("news.one", "Evening News", LoadedAt, LoadedAt.AddHours(1), null, null, null)],
                LoadedAt,
                "hash-fuente",
                "servidor.example.test"),
            CancellationToken.None);
        EpgGuideStore store = CreateStore();
        (await store.GetLegacyAsync(CancellationToken.None)).Should().NotBeNull();

        await store.ClearLegacyAsync(CancellationToken.None);

        (await store.GetLegacyAsync(CancellationToken.None)).Should().BeNull();
    }

    // Una guía descargada vacía (0 programas) con su fuente es una
    // copia válida: no fuerza re-descargar en cada arranque.
    [Fact]
    public async Task Should_ReturnEmptyGuide_When_SavedGuideHasNoProgrammes()
    {
        EpgGuideStore store = CreateStore();
        var empty = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>(),
            LoadedAt,
            "hash-fuente",
            "servidor.example.test");
        await store.SaveAsync("playlist-1", empty, CancellationToken.None);

        EpgGuide? loaded = await store.GetAsync("playlist-1", CancellationToken.None);

        loaded.Should().NotBeNull();
        loaded!.SourceHash.Should().Be("hash-fuente");
        loaded.ProgrammesByChannel.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_ReturnEmptyGuide_When_StoredProgrammesAreNull()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            Path.Combine(_directory, "epg.json"),
            """{"Programmes":null,"LoadedAt":"2026-12-09T20:00:00+00:00","SourceHash":"hash-fuente","SourceHost":"servidor.example.test"}""",
            TestContext.Current.CancellationToken);
        EpgGuideStore store = CreateStore();

        EpgGuide? legacy = await store.GetLegacyAsync(CancellationToken.None);

        legacy.Should().NotBeNull();
        legacy!.ProgrammesByChannel.Should().BeEmpty();
    }
}
