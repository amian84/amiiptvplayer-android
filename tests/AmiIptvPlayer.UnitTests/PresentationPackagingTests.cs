using System.Reflection;
using AmiIptvPlayer.App.ViewModels;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests;

// La presentación AmiIptv.Presentation (ViewModels y lógica de
// presentación) es net10.0 sin plataforma, para compartirla entre
// la app Android y la de Android TV: si empezara a referenciar
// MAUI o Android, dejaría de valer para las demás plataformas.
// La versión esperada es la del paquete (0.1.0 en
// src/AmiIptvPlayer.Presentation.props).
public sealed class PresentationPackagingTests
{
    private static readonly Assembly PresentationAssembly =
        typeof(ChannelsViewModel).Assembly;

    [Fact]
    public void Should_NotReferencePlatformAssemblies_When_PresentationIsPackaged()
    {
        string[] referenced = PresentationAssembly
            .GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToArray();

        referenced.Should().NotContain(name =>
            name.StartsWith("Microsoft.Maui", StringComparison.Ordinal)
            || name.StartsWith("Xamarin.Android", StringComparison.Ordinal)
            || name.StartsWith("AndroidX", StringComparison.Ordinal)
            || name.StartsWith("Mono.Android", StringComparison.Ordinal));
    }

    [Fact]
    public void Should_BeVersion010_When_PresentationIsPackaged() =>
        PresentationAssembly.GetName().Version.Should().Be(new Version(0, 1, 0, 0));
}
