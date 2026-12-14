using AmiIptvPlayer.App.Services;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Navigation;

public sealed class BackNavigationPolicyTests
{
    [Theory]
    [InlineData("//NotificationsPage")]
    [InlineData("//ChannelsPage")]
    [InlineData("//SettingsPage")]
    public void Should_GoHome_When_BackPressedInSection(string route) =>
        BackNavigationPolicy.Decide(route, navigationStackCount: 1, flyoutPresented: false)
            .Should().Be(BackNavigationAction.GoHome);

    [Fact]
    public void Should_ConfirmExit_When_BackPressedInHome() =>
        BackNavigationPolicy.Decide("//HomePage", navigationStackCount: 1, flyoutPresented: false)
            .Should().Be(BackNavigationAction.ConfirmExit);

    [Fact]
    public void Should_UseDefault_When_PageIsStacked() =>
        BackNavigationPolicy.Decide("//MoviesPage/MovieDetailPage", navigationStackCount: 2, flyoutPresented: false)
            .Should().Be(BackNavigationAction.Default);

    [Fact]
    public void Should_UseDefault_When_FlyoutIsPresented() =>
        BackNavigationPolicy.Decide("//HomePage", navigationStackCount: 1, flyoutPresented: true)
            .Should().Be(BackNavigationAction.Default);
}
