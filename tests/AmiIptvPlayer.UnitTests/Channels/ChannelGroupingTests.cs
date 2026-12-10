using AmiIptvPlayer.Domain.Channels;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.Channels;

public sealed class ChannelGroupingTests
{
    private static readonly Uri StreamUri = new("https://example.test/stream.m3u8");

    private static Channel Live(string title, string? tvgId = null) =>
        new(1, title, StreamUri, null, "Spain", DomainContentKind.Live, tvgId, null);

    private static Channel Movie(string title, string? tvgId = null) =>
        new(1, title, StreamUri, null, "Movies", DomainContentKind.Movie, tvgId, null);

    [Fact]
    public void Should_ReturnSameKey_When_TitlesDifferOnlyByQuality()
    {
        string key = ChannelGrouping.GroupKey(Live("La 1 HD 1080"));

        ChannelGrouping.GroupKey(Live("La 1 HD")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("La 1")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("La 1 FHD")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("LA 1 720")).Should().Be(key);
    }

    [Fact]
    public void Should_ReturnSameKey_When_TitlesDifferOnlyByVariantSuffix()
    {
        string key = ChannelGrouping.GroupKey(Live("Antena 3 HD"));

        ChannelGrouping.GroupKey(Live("Antena 3 FHD")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("Antena 3 A")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("Antena 3 B")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("Antena 3 opción A")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("Antena 3 opción B")).Should().Be(key);
    }

    [Fact]
    public void Should_ReturnSameKey_When_TvgIdMatchesTitleBaseName()
    {
        string key = ChannelGrouping.GroupKey(Live("La 1 HD 1080", "LA 1 ES"));

        // La variante con tvg-id agrupa con la variante sin él.
        ChannelGrouping.GroupKey(Live("La 1 HD")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("La 1 FHD", "LA 1 ES")).Should().Be(key);
    }

    [Fact]
    public void Should_ReturnDifferentKeys_When_TvgIdsDiffer() =>
        ChannelGrouping.GroupKey(Live("La 1 HD", "LA 1 ES"))
            .Should().NotBe(ChannelGrouping.GroupKey(Live("La 2 HD", "LA 2 ES")));

    [Fact]
    public void Should_ReturnSameKey_When_TitleHasCountryPrefix() =>
        ChannelGrouping.GroupKey(Live("ES - AMC Living"))
            .Should().Be(ChannelGrouping.GroupKey(Live("AMC Living HD")));

    [Fact]
    public void Should_ReturnSameKey_When_TitleHasTvePrefix() =>
        ChannelGrouping.GroupKey(Live("TVE LA 1 ES"))
            .Should().Be(ChannelGrouping.GroupKey(Live("LA 1")));

    [Fact]
    public void Should_ReturnDifferentKeys_When_ChannelsDiffer()
    {
        string key = ChannelGrouping.GroupKey(Live("La 1"));

        ChannelGrouping.GroupKey(Live("La 2")).Should().NotBe(key);
        ChannelGrouping.GroupKey(Live("Antena 3")).Should().NotBe(key);
    }

    [Fact]
    public void Should_ReturnDifferentKeys_When_RealHashChannelsDiffer() =>
        ChannelGrouping.GroupKey(Live("#0 ES"))
            .Should().NotBe(ChannelGrouping.GroupKey(Live("#Vamos ES")));

    [Fact]
    public void Should_ReturnDifferentKeys_When_KindDiffers() =>
        ChannelGrouping.GroupKey(Live("La 1"))
            .Should().NotBe(ChannelGrouping.GroupKey(Movie("La 1")));

    [Fact]
    public void Should_ReturnSameKey_When_TitleHasAccents() =>
        ChannelGrouping.GroupKey(Live("ES - Aragón TV"))
            .Should().Be(ChannelGrouping.GroupKey(Live("Aragon TV HD")));
}
