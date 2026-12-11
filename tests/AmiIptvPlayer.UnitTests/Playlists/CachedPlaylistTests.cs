using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.Playlists;

// Pauta 53: la caché guarda el hash de la URL de origen, nunca la URL
// (que puede llevar credenciales), y solo vale para esa misma lista.
public sealed class CachedPlaylistTests
{
    private static readonly Uri PlaylistUri = new("https://example.com/playlist.m3u?user=someone&password=secret");

    private static readonly Playlist SamplePlaylist = new(
        [new Channel(1, "News One", new Uri("https://example.test/news-one.m3u8"), null, "News", DomainContentKind.Live, null, null)],
        ["News"],
        null);

    private static readonly DateTimeOffset LoadedAt = new(2026, 12, 11, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Should_Match_When_SourceUrlIsTheSame()
    {
        var cached = CachedPlaylist.For(PlaylistUri, LoadedAt, SamplePlaylist);

        cached.Matches(PlaylistUri).Should().BeTrue();
        cached.Matches(new Uri(PlaylistUri.AbsoluteUri)).Should().BeTrue();
    }

    [Fact]
    public void Should_NotMatch_When_SourceUrlIsDifferent()
    {
        var cached = CachedPlaylist.For(PlaylistUri, LoadedAt, SamplePlaylist);

        cached.Matches(new Uri("https://example.com/other.m3u")).Should().BeFalse();
    }

    [Fact]
    public void Should_NotStoreTheUrl_When_CachedPlaylistIsCreated()
    {
        var cached = CachedPlaylist.For(PlaylistUri, LoadedAt, SamplePlaylist);

        cached.SourceUrlHash.Should().NotContain("someone");
        cached.SourceUrlHash.Should().NotContain("secret");
        cached.SourceUrlHash.Should().NotContain("playlist.m3u");
    }
}
