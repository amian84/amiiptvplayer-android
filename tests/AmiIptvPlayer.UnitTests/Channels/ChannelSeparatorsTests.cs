using AmiIptvPlayer.Domain.Channels;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Channels;

public sealed class ChannelSeparatorsTests
{
    [Theory]
    [InlineData("#1 ########## Spain")]
    [InlineData("=========== LATAM General")]
    [InlineData("###")]
    [InlineData("===")]
    [InlineData("---- ### ----")]
    [InlineData("Canal ### Extra")]
    public void Should_ReturnTrue_When_TitleHasThreeOrMoreSeparatorCharsInARow(string title) =>
        ChannelSeparators.IsSeparator(title).Should().BeTrue();

    [Theory]
    [InlineData("#0 ES")]
    [InlineData("#Vamos ES")]
    [InlineData("La 1")]
    [InlineData("Canal #1")]
    [InlineData("A ## B")]
    [InlineData("A == B")]
    [InlineData("")]
    [InlineData("   ")]
    public void Should_ReturnFalse_When_TitleHasNoSeparatorRun(string title) =>
        ChannelSeparators.IsSeparator(title).Should().BeFalse();

    [Fact]
    public void Should_ReturnFalse_When_TitleIsNull() =>
        ChannelSeparators.IsSeparator(null).Should().BeFalse();
}
