using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Channels;

// Pautas 77 y 79: las entradas sin título real («() [ES]» y
// similares) se omiten en canales, películas y series; no se
// muestran ni se agrupan como variantes.
public sealed class EntryTitleTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("() [ES]")]
    [InlineData("[ES]")]
    [InlineData("()")]
    [InlineData("(2024) [ES]")]
    [InlineData("[ES] ()")]
    [InlineData("- [ES]")]
    [InlineData("ES")]
    [InlineData("HD")]
    [InlineData("S01E01")]
    [InlineData("() [ES] S01E01")]
    [InlineData("##########")]
    public void Should_NotBeRealTitle_When_TitleIsOnlyMarkers(string? title) =>
        EntryTitle.HasRealTitle(title).Should().BeFalse();

    [Theory]
    [InlineData("La 1 HD")]
    [InlineData("ES - Antena 3")]
    [InlineData("Película (2024) [ES]")]
    [InlineData("[REC]")]
    [InlineData("1917")]
    [InlineData("Serie S01E01")]
    [InlineData("(500) días de verano")]
    [InlineData("M+ HD 1080")]
    public void Should_BeRealTitle_When_TitleHasAName(string title) =>
        EntryTitle.HasRealTitle(title).Should().BeTrue();
}
