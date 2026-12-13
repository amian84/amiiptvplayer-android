using System.Net;
using AmiIptvParser;
using AmiIptvPlayer.Application.Playlists;
using AmiIptvPlayer.Infrastructure.Playlists;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Playlists;

public sealed class PlaylistClientAdapterTests : IDisposable
{
    private ServiceProvider? _provider;

    public void Dispose() => _provider?.Dispose();
    private const string SampleM3U = """
        #EXTM3U
        #EXTINF:-1 tvg-id="news.one" group-title="News",News One
        https://example.test/news-one.m3u8
        #EXTINF:-1 tvg-id="sport.one" group-title="Sports",Sport One
        https://example.test/sport-one.m3u8
        """;

    [Fact]
    public async Task Should_LoadPlaylist_When_ResponseIsValidM3u()
    {
        PlaylistClientAdapter adapter = CreateAdapter(SampleM3U);

        PlaylistCatalog catalog = await adapter.LoadAsync(
            new Uri("https://example.com/playlist.m3u"),
            "AmiIptvPlayer/1.0 (Android)",
            PlaylistCatalogOptions.Default,
            CancellationToken.None);

        catalog.EntryCount.Should().Be(2);
        catalog.Playlist.Entries[0].Title.Should().Be("News One");
        catalog.Playlist.Entries[0].Kind.Should().Be(AmiIptvParser.ContentKind.Live);
        catalog.Playlist.Entries[1].Group.Should().Be("Sports");
        catalog.Groups().Should().BeEquivalentTo("News", "Sports");
        catalog.LoadedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Should_ThrowInvalidPlaylistFormat_When_ResponseIsHtml()
    {
        PlaylistClientAdapter adapter = CreateAdapter("<html><body>Not found</body></html>");

        Func<Task> act = async () => await adapter.LoadAsync(
            new Uri("https://example.com/playlist.m3u"),
            "AmiIptvPlayer/1.0 (Android)",
            PlaylistCatalogOptions.Default,
            CancellationToken.None);

        await act.Should().ThrowAsync<InvalidPlaylistFormatException>();
    }

    [Fact]
    public async Task Should_LoadPlaylistFromText_When_TextIsValid()
    {
        PlaylistClientAdapter adapter = CreateAdapter(SampleM3U);

        PlaylistCatalog catalog = await adapter.LoadFromTextAsync(
            SampleM3U,
            PlaylistCatalogOptions.Default,
            CancellationToken.None);

        catalog.EntryCount.Should().Be(2);
        catalog.Playlist.Entries[0].Title.Should().Be("News One");
        catalog.Playlist.Entries[1].Group.Should().Be("Sports");
    }

    [Fact]
    public async Task Should_ThrowInvalidPlaylistFormat_When_TextIsNotAPlaylist()
    {
        PlaylistClientAdapter adapter = CreateAdapter(SampleM3U);

        Func<Task> act = async () => await adapter.LoadFromTextAsync("<html>Not found</html>", PlaylistCatalogOptions.Default, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidPlaylistFormatException>();
    }

    private PlaylistClientAdapter CreateAdapter(string body)
    {
        var services = new ServiceCollection();
        services.AddHttpClient("Test").ConfigurePrimaryHttpMessageHandler(() => new FakeHandler(body));
        _provider = services.BuildServiceProvider();
        HttpClient client = _provider.GetRequiredService<IHttpClientFactory>().CreateClient("Test");
        return new PlaylistClientAdapter(client, NullLogger<PlaylistLoader>.Instance);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly string _body;

        public FakeHandler(string body)
        {
            _body = body;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_body),
            };
            return Task.FromResult(response);
        }
    }
}
