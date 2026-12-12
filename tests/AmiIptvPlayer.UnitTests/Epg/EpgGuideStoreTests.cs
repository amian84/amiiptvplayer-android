using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Epg;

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

    [Fact]
    public async Task Should_ReturnSavedGuideWithSource_When_GuideWasSaved()
    {
        var store = new EpgGuideStore(new JsonFileStore<EpgGuideFile>(Path.Combine(_directory, "epg.json")));
        var guide = new EpgGuide(
            new Dictionary<string, IReadOnlyList<EpgProgramme>>
            {
                ["news.one"] =
                [
                    new EpgProgramme(
                        "news.one",
                        "Evening News",
                        LoadedAt,
                        LoadedAt.AddHours(1),
                        null,
                        null,
                        null),
                ],
            },
            LoadedAt,
            "hash-fuente",
            "servidor.example.test");

        await store.SaveAsync(guide, CancellationToken.None);

        EpgGuide? loaded = await store.GetAsync(CancellationToken.None);
        loaded.Should().NotBeNull();
        loaded!.LoadedAt.Should().Be(LoadedAt);
        loaded.SourceHash.Should().Be("hash-fuente");
        loaded.SourceHost.Should().Be("servidor.example.test");
        loaded.GetProgrammes("news.one").Should().ContainSingle(programme => programme.Title == "Evening News");
    }

    // Ficheros de antes de la pauta 60, sin identidad de fuente: se
    // siguen leyendo y la guía se vuelve a descargar de la fuente
    // actual porque su hash es null.
    [Fact]
    public async Task Should_LoadLegacyGuide_When_FileHasNoSource()
    {
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "epg.json");
        await File.WriteAllTextAsync(
            path,
            """{"Programmes":[{"ChannelId":"news.one","Title":"Evening News","Start":"2026-12-09T20:00:00+00:00","End":"2026-12-09T21:00:00+00:00","Description":null,"Category":null,"IconUrl":null}],"LoadedAt":"2026-12-09T20:00:00+00:00"}""",
            TestContext.Current.CancellationToken);
        var store = new EpgGuideStore(new JsonFileStore<EpgGuideFile>(path));

        EpgGuide? loaded = await store.GetAsync(CancellationToken.None);

        loaded.Should().NotBeNull();
        loaded!.SourceHash.Should().BeNull();
        loaded.SourceHost.Should().BeNull();
    }
}
