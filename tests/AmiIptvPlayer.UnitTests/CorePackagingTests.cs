using System.Reflection;
using AmiIptvPlayer.Application.Configuration;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.DependencyInjection;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests;

// El núcleo AmiIptv.Core (Domain + Application + Infrastructure) es
// net10.0 sin plataforma: si un ensamblado del núcleo empezara a
// referenciar MAUI o Android, dejaría de poder mudarse a su propio
// repositorio y a las demás plataformas.
public sealed class CorePackagingTests
{
    private static readonly Assembly[] CoreAssemblies =
    [
        typeof(Channel).Assembly,
        typeof(ConfigurationTransferService).Assembly,
        typeof(InfrastructureExtensions).Assembly,
    ];

    [Fact]
    public void Should_NotReferencePlatformAssemblies_When_CoreIsPackaged()
    {
        string[] referenced = CoreAssemblies
            .SelectMany(assembly => assembly.GetReferencedAssemblies())
            .Select(name => name.Name ?? string.Empty)
            .ToArray();

        referenced.Should().NotContain(name =>
            name.StartsWith("Microsoft.Maui", StringComparison.Ordinal)
            || name.StartsWith("Xamarin.Android", StringComparison.Ordinal)
            || name.StartsWith("AndroidX", StringComparison.Ordinal)
            || name.StartsWith("Mono.Android", StringComparison.Ordinal));
    }

    [Fact]
    public void Should_ShareTheSameVersion_When_CoreIsPackaged()
    {
        Version?[] versions = CoreAssemblies
            .Select(assembly => assembly.GetName().Version)
            .Distinct()
            .ToArray();

        versions.Should().ContainSingle().Which.Should().Be(new Version(0, 1, 0, 0));
    }
}
