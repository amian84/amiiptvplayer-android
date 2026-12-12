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

    private static Channel LiveInGroup(string title, string? group) =>
        new(1, title, StreamUri, null, group, DomainContentKind.Live, null, null);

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

    // Pauta 25: "M+ HD 1080", "M+ HD" y "M+ SD" son un solo canal con
    // popup de variantes. Antes no agrupaban: el token "sd" no estaba
    // en QualityTokens ("M+ SD" daba "msd" en vez de "m") y el tvg-id
    // mandaba sobre el título, así que tvg-ids distintos por variante
    // daban claves distintas.
    [Fact]
    public void Should_ReturnSameKey_When_MovistarPlusVariantsDifferByQuality()
    {
        string key = ChannelGrouping.GroupKey(Live("M+ HD 1080"));

        ChannelGrouping.GroupKey(Live("M+ HD")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("M+ SD")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("M+")).Should().Be(key);
    }

    [Fact]
    public void Should_ReturnSameKey_When_MovistarPlusVariantsHaveDifferentTvgIds()
    {
        string key = ChannelGrouping.GroupKey(Live("M+ HD 1080", "M+ HD 1080"));

        ChannelGrouping.GroupKey(Live("M+ HD", "M+ HD")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("M+ SD", "M+ SD")).Should().Be(key);
    }

    [Fact]
    public void Should_ReturnDifferentKeys_When_MOriginalesIsComparedWithMovistarPlus() =>
        ChannelGrouping.GroupKey(Live("M. Originales"))
            .Should().NotBe(ChannelGrouping.GroupKey(Live("M+ HD")));

    [Fact]
    public void Should_ReturnSameKey_When_LaUnoVariantsHaveDifferentTvgIds()
    {
        string key = ChannelGrouping.GroupKey(Live("La 1 HD 1080", "LA 1 HD"));

        ChannelGrouping.GroupKey(Live("La 1 HD", "LA 1 HD")).Should().Be(key);
        ChannelGrouping.GroupKey(Live("La 1 SD", "LA 1 SD")).Should().Be(key);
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

    // Pauta 56: el mismo nombre base en grupos distintos no agrupa.
    // Antes la clave no llevaba el grupo y "AXN HD" del grupo nacional
    // se fundía con el de los grupos regionales en un solo elemento
    // con once variantes, y al elegir una podía salir el stream de
    // otro grupo (Asturias/Aragón).
    [Fact]
    public void Should_ReturnDifferentKeys_When_SameBaseNameIsInDifferentGroups()
    {
        string key = ChannelGrouping.GroupKey(LiveInGroup("AXN HD 1080", "Spain"));

        ChannelGrouping.GroupKey(LiveInGroup("AXN HD", "Spain")).Should().Be(key);
        ChannelGrouping.GroupKey(LiveInGroup("AXN", "Spain")).Should().Be(key);
        ChannelGrouping.GroupKey(LiveInGroup("AXN HD", "Regionales")).Should().NotBe(key);
        ChannelGrouping.GroupKey(LiveInGroup("AXN HD", "Asturias")).Should().NotBe(key);
        ChannelGrouping.GroupKey(LiveInGroup("AXN HD", null)).Should().NotBe(key);
    }

    // El grupo se normaliza solo en caja/tildes/espaciado: "ESPAÑA" y
    // "Espana" son el mismo grupo, pero "España HD" es otro grupo de
    // la lista y no se funde con "España".
    [Fact]
    public void Should_ReturnSameKey_When_GroupDiffersOnlyByCaseAndAccents()
    {
        string key = ChannelGrouping.GroupKey(LiveInGroup("AXN HD", "ESPAÑA"));

        ChannelGrouping.GroupKey(LiveInGroup("AXN", "Espana")).Should().Be(key);
        ChannelGrouping.GroupKey(LiveInGroup("AXN HD", "España HD")).Should().NotBe(key);
    }

    // Pauta 56: el "+" distingue "M+" de un "M" genérico; las
    // variantes de calidad de M+ siguen agrupando (tests de arriba).
    [Fact]
    public void Should_ReturnDifferentKeys_When_MovistarPlusIsComparedWithPlainM() =>
        ChannelGrouping.GroupKey(Live("M+ HD"))
            .Should().NotBe(ChannelGrouping.GroupKey(Live("M HD")));

    // Pauta 56: un nombre base demasiado genérico o corto no colapsa
    // variantes de calidad de canales distintos.
    [Fact]
    public void Should_ReturnDifferentKeys_When_BaseNameIsTooGeneric()
    {
        ChannelGrouping.GroupKey(Live("TV HD"))
            .Should().NotBe(ChannelGrouping.GroupKey(Live("TV SD")));
        ChannelGrouping.GroupKey(Live("Canal HD"))
            .Should().NotBe(ChannelGrouping.GroupKey(Live("Canal SD")));
        ChannelGrouping.GroupKey(Live("M HD"))
            .Should().NotBe(ChannelGrouping.GroupKey(Live("M SD")));
    }

    // Pauta 56: en el selector, las variantes con el título repetido
    // se distinguen con el grupo entre paréntesis.
    [Fact]
    public void Should_DistinguishVariantLabelsWithGroup_When_TitlesRepeat()
    {
        IReadOnlyList<string> labels = ChannelGrouping.VariantLabels(
            [LiveInGroup("AXN HD", "Spain"), LiveInGroup("AXN HD", "Regionales"), LiveInGroup("AXN", "Spain")]);

        labels.Should().Equal("AXN HD (Spain)", "AXN HD (Regionales)", "AXN");
    }

    // Pauta 56: mismo título y mismo grupo, las etiquetas se numeran
    // para que cada entrada del selector sea elegible (antes la
    // elección caía siempre en la primera con ese título).
    [Fact]
    public void Should_NumberVariantLabels_When_TitleAndGroupRepeat()
    {
        IReadOnlyList<string> labels = ChannelGrouping.VariantLabels(
            [LiveInGroup("AXN HD", "Spain"), LiveInGroup("AXN HD", "Spain"), LiveInGroup("AXN HD", "Spain")]);

        labels.Should().Equal("AXN HD (Spain) (1)", "AXN HD (Spain) (2)", "AXN HD (Spain) (3)");
        labels.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Should_KeepVariantLabelsUnchanged_When_TitlesAreUnique()
    {
        IReadOnlyList<string> labels = ChannelGrouping.VariantLabels(
            [Live("M+ HD 1080"), Live("M+ HD"), Live("M+ SD")]);

        labels.Should().Equal("M+ HD 1080", "M+ HD", "M+ SD");
    }
}
