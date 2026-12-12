using AmiIptvPlayer.Domain.Epg;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Epg;

// Pauta 60: la EPG por defecto se deriva de la URL de la lista activa
// (mismo esquema, host, puerto y datos de acceso, ruta xmltv.php).
// Las credenciales de estos tests son de ejemplo.
public sealed class EpgSourceTests
{
    [Theory]
    [InlineData(
        "http://servidor.example.test:8080/get.php?username=usuario&password=clave&type=m3u_plus&output=ts",
        "http://servidor.example.test:8080/xmltv.php?username=usuario&password=clave")]
    [InlineData(
        "https://servidor.example.test/listas/usuario/lista.m3u?password=clave&username=usuario",
        "https://servidor.example.test/xmltv.php?username=usuario&password=clave")]
    [InlineData(
        "http://servidor.example.test:25461/get.php?username=usuario%40example.test&password=cla%26ve%3D1",
        "http://servidor.example.test:25461/xmltv.php?username=usuario%40example.test&password=cla%26ve%3D1")]
    [InlineData(
        "http://servidor.example.test/get.php?USERNAME=usuario&PASSWORD=clave",
        "http://servidor.example.test/xmltv.php?username=usuario&password=clave")]
    [InlineData(
        "http://[2001:db8::1]:8080/get.php?username=usuario&password=clave",
        "http://[2001:db8::1]:8080/xmltv.php?username=usuario&password=clave")]
    public void Should_DeriveXmltvUrl_When_PlaylistUrlHasXtreamCredentials(
        string playlistUrl,
        string expected)
    {
        string? derived = EpgSource.DeriveDefaultUrl(new Uri(playlistUrl));

        derived.Should().Be(expected);
    }

    [Theory]
    [InlineData("https://example.test/lista.m3u")]
    [InlineData("https://example.test/get.php?username=usuario")]
    [InlineData("https://example.test/get.php?password=clave")]
    [InlineData("https://example.test/get.php?username=&password=clave")]
    [InlineData("https://example.test/get.php?username=usuario&password=")]
    [InlineData("ftp://example.test/get.php?username=usuario&password=clave")]
    public void Should_ReturnNull_When_PlaylistUrlHasNoXtreamCredentials(string playlistUrl)
    {
        string? derived = EpgSource.DeriveDefaultUrl(new Uri(playlistUrl));

        derived.Should().BeNull();
    }

    [Fact]
    public void Should_ReturnNull_When_ThereIsNoActivePlaylist() =>
        EpgSource.DeriveDefaultUrl(null).Should().BeNull();

    [Fact]
    public void Should_HashSourceWithoutCredentials_When_ComputingSourceHash()
    {
        const string url = "http://servidor.example.test:8080/xmltv.php?username=usuario&password=clave";

        string hash = EpgSource.ComputeSourceHash(url);

        hash.Should().Be(EpgSource.ComputeSourceHash(url));
        hash.Should().NotContain("usuario");
        hash.Should().NotContain("clave");
        hash.Should().NotBe(EpgSource.ComputeSourceHash("https://example.test/epg.xml"));
    }
}
