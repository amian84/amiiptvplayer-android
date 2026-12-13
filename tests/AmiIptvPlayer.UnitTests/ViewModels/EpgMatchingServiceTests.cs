using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.ViewModels;

// Decisión de David (revisión PR #3): matching EPG solo por tvg-id.
// Sin tvg-id que case, el canal no tiene EPG aunque el título o el
// logo coincidan con un canal de la guía.
public sealed class EpgMatchingServiceTests
{
    private static readonly Uri NewsUri = new("https://example.test/news-one.m3u8");
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 13, 16, 30, 0, TimeSpan.Zero);

    private static EpgGuide Guide() => new(
        new Dictionary<string, IReadOnlyList<EpgProgramme>>
        {
            ["la1.es"] =
            [
                new EpgProgramme("la1.es", "Telediario", FixedNow.AddHours(-1), FixedNow.AddHours(1), null, null, null),
            ],
            ["antena3hd.es"] =
            [
                new EpgProgramme("antena3hd.es", "La Mesa", FixedNow.AddHours(-1), FixedNow.AddHours(1), null, null, null),
            ],
        },
        FixedNow);

    private static Channel ChannelWith(string title, string? tvgId, string? logoUrl = null) =>
        new(1, title, NewsUri, logoUrl, "Spain", DomainContentKind.Live, tvgId, null);

    [Fact]
    public void Should_Match_When_TvgIdIsExact()
    {
        var service = new EpgMatchingService();

        service.FindEpgChannelId(Guide(), ChannelWith("Lo que sea", "la1.es"))
            .Should().Be("la1.es");
    }

    [Fact]
    public void Should_Match_When_TvgIdSlugDiffersByQualityAndCountryTokens()
    {
        var service = new EpgMatchingService();

        service.FindProgrammes(Guide(), ChannelWith("Lo que sea", "La 1 HD ES"))
            .Should().ContainSingle(programme => programme.Title == "Telediario");
        service.FindProgrammes(Guide(), ChannelWith("Lo que sea", "Antena 3 ES"))
            .Should().ContainSingle(programme => programme.Title == "La Mesa");
    }

    [Fact]
    public void Should_NotMatch_When_ChannelHasNoTvgIdButTitleMatches()
    {
        var service = new EpgMatchingService();

        service.FindProgrammes(Guide(), ChannelWith("La 1 ES", null))
            .Should().BeEmpty();
    }

    [Fact]
    public void Should_NotMatch_When_LogoHasEpgIdButTvgIdIsMissing()
    {
        var service = new EpgMatchingService();

        service.FindProgrammes(Guide(), ChannelWith("Canal", null, "https://example.test/es/LA1.es.png"))
            .Should().BeEmpty();
    }

    [Fact]
    public void Should_NotMatch_When_TvgIdIsNotInGuideEvenIfTitleMatches()
    {
        var service = new EpgMatchingService();

        service.FindProgrammes(Guide(), ChannelWith("La 1 ES", "otro.es"))
            .Should().BeEmpty();
    }

    [Fact]
    public void Should_IgnorePersistedTitleMatch_When_BuildingMatches()
    {
        var service = new EpgMatchingService();
        var saved = new EpgMatchSet(
            "id",
            FixedNow,
            [
                new EpgChannelMatch(NewsUri.AbsoluteUri, "la1.es"),
                new EpgChannelMatch(NewsUri.AbsoluteUri, "antena3hd.es"),
            ]);

        EpgMatchingService.MatchingResult result = service.BuildMatchesAndDiagnostics(
            "Test",
            [ChannelWith("La 1 ES", null)],
            Guide(),
            saved,
            FixedNow);

        result.MatchedCount.Should().Be(0);
        result.Matches.Should().BeEmpty();
        result.Report.Should().Contain("Matching: solo por tvg-id");
    }

    [Fact]
    public void Should_NotBreak_When_PersistedMatchesHaveDuplicateUrls()
    {
        var service = new EpgMatchingService();
        var saved = new EpgMatchSet(
            "id",
            FixedNow,
            [
                new EpgChannelMatch(NewsUri.AbsoluteUri, "la1.es"),
                new EpgChannelMatch(NewsUri.AbsoluteUri, "la1.es"),
            ]);

        EpgMatchingService.MatchingResult result = service.BuildMatchesAndDiagnostics(
            "Test",
            [ChannelWith("Canal", "la1.es")],
            Guide(),
            saved,
            FixedNow);

        result.MatchedCount.Should().Be(1);
        result.Matches[NewsUri.AbsoluteUri].Should().Be("la1.es");
    }
}
