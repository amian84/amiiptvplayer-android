using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Application.Themes;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Themes;

public sealed class ThemeServiceTests
{
    private static ThemeService CreateService(IThemeStore store, IThemeApplier applier) =>
        new(store, applier, NullLogger<ThemeService>.Instance);

    [Fact]
    public async Task Should_ApplyPreset_When_PresetIsSelected()
    {
        IThemeStore store = Substitute.For<IThemeStore>();
        IThemeApplier applier = Substitute.For<IThemeApplier>();
        ThemeService service = CreateService(store, applier);

        Result<ThemeChoice> result = await service.ApplyAsync(new ThemeChoice(ThemePreset.Blue, null, true), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.AccentHex.Should().Be("#3B82F6");
        await store.Received(1).SaveAsync(Arg.Is<ThemeChoice>(c => c.Preset == ThemePreset.Blue), Arg.Any<CancellationToken>());
        await applier.Received(1).ApplyAsync(Arg.Is<ThemeChoice>(c => c.Preset == ThemePreset.Blue), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ReturnFailure_When_CustomHexIsInvalid()
    {
        IThemeStore store = Substitute.For<IThemeStore>();
        IThemeApplier applier = Substitute.For<IThemeApplier>();
        ThemeService service = CreateService(store, applier);

        Result<ThemeChoice> result = await service.ApplyAsync(new ThemeChoice(ThemePreset.Custom, "red", true), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError!.Code.Should().Be("theme.invalid_hex");
        await store.DidNotReceive().SaveAsync(Arg.Any<ThemeChoice>(), Arg.Any<CancellationToken>());
        await applier.DidNotReceive().ApplyAsync(Arg.Any<ThemeChoice>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_SaveCustomHex_When_HexIsValid()
    {
        IThemeStore store = Substitute.For<IThemeStore>();
        IThemeApplier applier = Substitute.For<IThemeApplier>();
        ThemeService service = CreateService(store, applier);

        Result<ThemeChoice> result = await service.ApplyAsync(new ThemeChoice(ThemePreset.Custom, "#ff0000", true), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.AccentHex.Should().Be("#FF0000");
        result.Value.CustomHex.Should().Be("#FF0000");
    }

    [Fact]
    public async Task Should_ResetToDefault_When_ResetIsRequested()
    {
        IThemeStore store = Substitute.For<IThemeStore>();
        IThemeApplier applier = Substitute.For<IThemeApplier>();
        ThemeService service = CreateService(store, applier);

        Result<ThemeChoice> result = await service.ResetAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Preset.Should().Be(ThemePreset.Teal);
        result.Value.AccentHex.Should().Be("#14B8A6");
        await store.Received(1).SaveAsync(Arg.Is<ThemeChoice>(c => c.Preset == ThemePreset.Teal), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_NormalizeCustomHexToNull_When_PresetIsNotCustom()
    {
        IThemeStore store = Substitute.For<IThemeStore>();
        IThemeApplier applier = Substitute.For<IThemeApplier>();
        ThemeService service = CreateService(store, applier);

        Result<ThemeChoice> result = await service.ApplyAsync(new ThemeChoice(ThemePreset.Blue, "#FF0000", true), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CustomHex.Should().BeNull();
        result.Value.AccentHex.Should().Be("#3B82F6");
    }

    [Fact]
    public async Task Should_ReturnDefault_When_NoThemeIsStored()
    {
        IThemeStore store = Substitute.For<IThemeStore>();
        store.GetAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ThemeChoice?>(null));
        IThemeApplier applier = Substitute.For<IThemeApplier>();
        ThemeService service = CreateService(store, applier);

        Result<ThemeChoice> result = await service.GetCurrentAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Preset.Should().Be(ThemePreset.Teal);
        result.Value.IsDark.Should().BeTrue();
    }
}
