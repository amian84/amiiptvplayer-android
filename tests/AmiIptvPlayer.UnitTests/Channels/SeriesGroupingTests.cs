using AmiIptvPlayer.Domain.Channels;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.Channels;

public sealed class SeriesGroupingTests
{
    [Theory]
    [InlineData("Sausage Party: Foodtopia (2024) S01E03", "Sausage Party: Foodtopia")]
    [InlineData("Queen of the South (2016) - English S04E02", "Queen of the South")]
    [InlineData("La Casa de Papel (2017) S01E01 [ES]", "La Casa de Papel")]
    [InlineData("Elite S03E02 FHD", "Elite")]
    [InlineData("Breaking Bad S01E01 HD", "Breaking Bad")]
    [InlineData("Show S02", "Show")]
    [InlineData("Show S01E01 ES", "Show")]
    [InlineData("Show: The Return S01E01", "Show: The Return")]
    [InlineData("Los Simpson S10E05", "Los Simpson")]
    [InlineData("Aquellos maravillosos años E1", "Aquellos maravillosos años")]
    [InlineData("Aquellos maravillosos años E2 FHD", "Aquellos maravillosos años")]
    [InlineData("Aquellos maravillosos años T1 E1", "Aquellos maravillosos años")]
    [InlineData("Aquellos maravillosos años T1E2", "Aquellos maravillosos años")]
    [InlineData("Aquellos maravillosos años Capítulo 1", "Aquellos maravillosos años")]
    [InlineData("Aquellos maravillosos años Capitulo 2", "Aquellos maravillosos años")]
    [InlineData("Show T2", "Show")]
    public void Should_StripYearEpisodeCodeAndNoise_When_BaseTitleIsParsed(string title, string expected) =>
        SeriesGrouping.BaseTitle(title).Should().Be(expected);

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void Should_ReturnEmpty_When_BaseTitleHasNoTitle(string? title, string expected) =>
        SeriesGrouping.BaseTitle(title).Should().Be(expected);

    [Theory]
    [InlineData("Sausage Party: Foodtopia (2024) S01E03", 1)]
    [InlineData("Queen of the South (2016) - English S04E02", 4)]
    [InlineData("Show S02", 2)]
    [InlineData("Show s03e01", 3)]
    [InlineData("Show T1 E1", 1)]
    [InlineData("Show T2", 2)]
    public void Should_ReturnSeasonNumber_When_TitleHasSeasonCode(string title, int expected) =>
        SeriesGrouping.SeasonNumber(title).Should().Be(expected);

    [Theory]
    [InlineData("Show sin código")]
    [InlineData("Show (2024)")]
    [InlineData("Show E1")]
    [InlineData("Show Capítulo 1")]
    [InlineData(null)]
    public void Should_ReturnNullSeason_When_TitleHasNoSeasonCode(string? title) =>
        SeriesGrouping.SeasonNumber(title).Should().BeNull();

    [Theory]
    [InlineData("Sausage Party: Foodtopia (2024) S01E03", 3)]
    [InlineData("Queen of the South (2016) - English S04E02", 2)]
    [InlineData("Show S02", null)]
    [InlineData("Show sin código", null)]
    [InlineData("Show E1", 1)]
    [InlineData("Show E12", 12)]
    [InlineData("Show T1 E3", 3)]
    [InlineData("Show Capítulo 1", 1)]
    [InlineData("Show Capitulo 2", 2)]
    public void Should_ReturnEpisodeNumber_When_TitleHasEpisodeCode(string title, int? expected) =>
        SeriesGrouping.EpisodeNumber(title).Should().Be(expected);

    [Fact]
    public void Should_NotStripEpisodeSuffix_When_TitleIsOnlyTheSuffix()
    {
        // "E1" solo es el título, no un sufijo: no se vacía el base.
        SeriesGrouping.BaseTitle("E1").Should().Be("E1");
        SeriesGrouping.BaseTitle("T1").Should().Be("T1");
    }

    [Fact]
    public void Should_GroupEpisodesBySeries_When_EpisodesShareBaseTitle()
    {
        Channel[] episodes = new[]
        {
            Episode(1, "Sausage Party: Foodtopia (2024) S01E01", "https://example.test/s1e1.m3u8"),
            Episode(2, "Sausage Party: Foodtopia (2024) S01E02", "https://example.test/s1e2.m3u8"),
            Episode(3, "Sausage Party: Foodtopia (2024) S02E01", "https://example.test/s2e1.m3u8"),
            Episode(4, "Queen of the South (2016) - English S04E02", "https://example.test/q1.m3u8"),
        };

        IReadOnlyList<SeriesGroup> groups = SeriesGrouping.GroupEpisodes(episodes);

        // Las series salen ordenadas alfabéticamente por título.
        groups.Should().HaveCount(2);
        groups[0].Title.Should().Be("Queen of the South");
        groups[0].EpisodeCount.Should().Be(1);
        groups[1].Title.Should().Be("Sausage Party: Foodtopia");
        groups[1].EpisodeCount.Should().Be(3);
        groups[1].SeasonCount.Should().Be(2);
    }

    [Fact]
    public void Should_GroupBareEpisodeSuffixes_When_EpisodesHaveNoSeasonCode()
    {
        Channel[] episodes = new[]
        {
            Episode(1, "Aquellos maravillosos años E3", "https://example.test/e3.m3u8"),
            Episode(2, "Aquellos maravillosos años E1", "https://example.test/e1.m3u8"),
            Episode(3, "Aquellos maravillosos años E2", "https://example.test/e2.m3u8"),
        };

        IReadOnlyList<SeriesGroup> groups = SeriesGrouping.GroupEpisodes(episodes);

        SeriesGroup group = groups.Should().ContainSingle().Subject;
        group.Title.Should().Be("Aquellos maravillosos años");
        group.EpisodeCount.Should().Be(3);
        group.Seasons.Should().ContainSingle(season => season.Label == "Sin temporada");
        group.Seasons[0].Episodes.Select(episode => episode.Title).Should().ContainInOrder(
            "Aquellos maravillosos años E1",
            "Aquellos maravillosos años E2",
            "Aquellos maravillosos años E3");
    }

    [Fact]
    public void Should_GroupChapterSuffixes_When_EpisodesUseCapitulo()
    {
        Channel[] episodes = new[]
        {
            Episode(1, "Show Capítulo 2", "https://example.test/c2.m3u8"),
            Episode(2, "Show Capítulo 1", "https://example.test/c1.m3u8"),
            Episode(3, "Show Capitulo 3", "https://example.test/c3.m3u8"),
        };

        IReadOnlyList<SeriesGroup> groups = SeriesGrouping.GroupEpisodes(episodes);

        SeriesGroup group = groups.Should().ContainSingle().Subject;
        group.Title.Should().Be("Show");
        group.EpisodeCount.Should().Be(3);
        group.Seasons.Should().ContainSingle(season => season.Label == "Sin temporada");
        group.Seasons[0].Episodes.Select(episode => episode.Title).Should().ContainInOrder(
            "Show Capítulo 1",
            "Show Capítulo 2",
            "Show Capitulo 3");
    }

    [Fact]
    public void Should_GroupSpanishSeasonSuffixes_When_EpisodesUseT1E1()
    {
        Channel[] episodes = new[]
        {
            Episode(1, "Show T1 E2", "https://example.test/t1e2.m3u8"),
            Episode(2, "Show T1 E1", "https://example.test/t1e1.m3u8"),
            Episode(3, "Show T2 E1", "https://example.test/t2e1.m3u8"),
        };

        IReadOnlyList<SeriesGroup> groups = SeriesGrouping.GroupEpisodes(episodes);

        SeriesGroup group = groups.Should().ContainSingle().Subject;
        group.Title.Should().Be("Show");
        group.EpisodeCount.Should().Be(3);
        group.SeasonCount.Should().Be(2);
        group.Seasons.Select(season => season.Label).Should().ContainInOrder("Temporada 1", "Temporada 2");
        group.Seasons[0].Episodes.Select(episode => episode.Title).Should().ContainInOrder("Show T1 E1", "Show T1 E2");
    }

    [Fact]
    public void Should_SortSeriesAlphabetically_When_GroupingEpisodes()
    {
        Channel[] episodes = new[]
        {
            Episode(1, "Zorro S01E01", "https://example.test/zorro.m3u8"),
            Episode(2, "Águila S01E01", "https://example.test/aguila.m3u8"),
            Episode(3, "banana S01E01", "https://example.test/banana.m3u8"),
            Episode(4, "Casa S01E01", "https://example.test/casa.m3u8"),
        };

        IReadOnlyList<SeriesGroup> groups = SeriesGrouping.GroupEpisodes(episodes);

        // Sin distinguir mayúsculas ni tildes: Águila va con la A.
        groups.Select(group => group.Title).Should().ContainInOrder("Águila", "banana", "Casa", "Zorro");
    }

    [Fact]
    public void Should_SortSeasonsAndEpisodes_When_GroupingEpisodes()
    {
        Channel[] episodes = new[]
        {
            Episode(1, "Show S02E02", "https://example.test/s2e2.m3u8"),
            Episode(2, "Show S01E02", "https://example.test/s1e2.m3u8"),
            Episode(3, "Show S01E01", "https://example.test/s1e1.m3u8"),
            Episode(4, "Show S02E01", "https://example.test/s2e1.m3u8"),
        };

        IReadOnlyList<SeriesGroup> groups = SeriesGrouping.GroupEpisodes(episodes);

        SeriesGroup group = groups.Should().ContainSingle().Subject;
        group.Seasons.Should().HaveCount(2);
        group.Seasons[0].Label.Should().Be("Temporada 1");
        group.Seasons[0].Episodes.Select(episode => episode.Title).Should().ContainInOrder("Show S01E01", "Show S01E02");
        group.Seasons[1].Label.Should().Be("Temporada 2");
        group.Seasons[1].Episodes.Select(episode => episode.Title).Should().ContainInOrder("Show S02E01", "Show S02E02");
    }

    [Fact]
    public void Should_PutEpisodesWithoutSeasonCodeInSeasonless_When_GroupingEpisodes()
    {
        Channel[] episodes = new[]
        {
            Episode(1, "Show S01E01", "https://example.test/s1e1.m3u8"),
            Episode(2, "Show (2024)", "https://example.test/especial.m3u8"),
        };

        IReadOnlyList<SeriesGroup> groups = SeriesGrouping.GroupEpisodes(episodes);

        SeriesGroup group = groups.Should().ContainSingle().Subject;
        group.Seasons.Should().HaveCount(2);
        group.Seasons[0].Label.Should().Be("Temporada 1");
        group.Seasons[1].Label.Should().Be("Sin temporada");
        group.Seasons[1].Number.Should().BeNull();
        group.Seasons[1].Episodes.Should().ContainSingle(episode => episode.Title == "Show (2024)");
    }

    [Fact]
    public void Should_UseFirstLogo_When_GroupingEpisodes()
    {
        Channel[] episodes = new[]
        {
            Episode(1, "Show S01E01", "https://example.test/s1e1.m3u8", null),
            Episode(2, "Show S01E02", "https://example.test/s1e2.m3u8", "https://example.test/show.png"),
        };

        IReadOnlyList<SeriesGroup> groups = SeriesGrouping.GroupEpisodes(episodes);

        groups.Should().ContainSingle(group => group.LogoUrl == "https://example.test/show.png");
    }

    [Fact]
    public void Should_IgnoreNonEpisodes_When_GroupingEpisodes()
    {
        Channel[] entries = new[]
        {
            Episode(1, "Show S01E01", "https://example.test/s1e1.m3u8"),
            new Channel(2, "Show", new Uri("https://example.test/show.m3u8"), null, "Series", DomainContentKind.Movie, null, null),
            new Channel(3, "Show", new Uri("https://example.test/show-live.m3u8"), null, "Series", DomainContentKind.Live, null, null),
        };

        IReadOnlyList<SeriesGroup> groups = SeriesGrouping.GroupEpisodes(entries);

        groups.Should().ContainSingle(group => group.EpisodeCount == 1);
    }

    [Fact]
    public void Should_GroupTogether_When_BaseTitlesDifferOnlyByYear()
    {
        // El año se quita del título base, así que dos series con el mismo
        // nombre y distinto año se agrupan juntas: es la clave pedida.
        Channel[] episodes = new[]
        {
            Episode(1, "Show (2010) S01E01", "https://example.test/s2010.m3u8"),
            Episode(2, "Show (2024) S01E01", "https://example.test/s2024.m3u8"),
        };

        IReadOnlyList<SeriesGroup> groups = SeriesGrouping.GroupEpisodes(episodes);

        groups.Should().ContainSingle(group => group.EpisodeCount == 2);
    }

    private static Channel Episode(int number, string title, string url, string? logoUrl = null) =>
        new(number, title, new Uri(url), logoUrl, "Series", DomainContentKind.Episode, null, null);
}
