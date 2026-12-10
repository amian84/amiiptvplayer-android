using System.Net;
using System.Text;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using AmiIptvPlayer.Infrastructure.Epg;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Epg;

public sealed class EpgServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "AmiIptvPlayerTests", Guid.NewGuid().ToString("N"));
    private readonly IXmlTvParser _parser = Substitute.For<IXmlTvParser>();
    private readonly IEpgGuideStore _guideStore = Substitute.For<IEpgGuideStore>();
    private ServiceProvider? _provider;

    private static readonly DateTimeOffset LoadedAt = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    private const string ValidUrl = "https://example.test/epg.xml";

    public void Dispose()
    {
        _provider?.Dispose();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    [Fact]
    public async Task Should_ReturnNotConfiguredFailure_When_RefreshHasNoUrl()
    {
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.RefreshAsync(CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Code.Should().Be("epg.not_configured");
    }

    [Fact]
    public async Task Should_SaveGuideAndReturnSuccess_When_LoadFromUrlReturnsHttp200()
    {
        EpgGuide guide = CreateGuide();
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(guide);
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.LoadFromUrlAsync(ValidUrl, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(guide);
        await _guideStore.Received(1).SaveAsync(guide, Arg.Any<CancellationToken>());
        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().Be(guide);
        (await service.GetLastUpdatedAsync(CancellationToken.None)).Should().Be(LoadedAt);
    }

    [Fact]
    public async Task Should_ReturnDownloadFailed_When_LoadFromUrlReturnsHttp404()
    {
        EpgService service = CreateService("<tv></tv>", HttpStatusCode.NotFound);

        Result<EpgGuide> result = await service.LoadFromUrlAsync(ValidUrl, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Code.Should().Be("epg.download_failed");
        await _guideStore.DidNotReceive().SaveAsync(Arg.Any<EpgGuide>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ReturnInvalidFormat_When_ParserRejectsTheDocument()
    {
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(_ => throw new InvalidDataException("No <tv> root."));
        EpgService service = CreateService("<html></html>");

        Result<EpgGuide> result = await service.LoadFromUrlAsync(ValidUrl, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Code.Should().Be("epg.invalid_format");
    }

    [Fact]
    public async Task Should_ReturnInvalidUrlFailure_When_SaveEpgUrlReceivesInvalidUrl()
    {
        EpgService service = CreateService("<tv></tv>");

        (await service.SaveEpgUrlAsync("not a url", CancellationToken.None)).IsFailure.Should().BeTrue();
        (await service.SaveEpgUrlAsync("ftp://example.test/epg.xml", CancellationToken.None)).IsFailure.Should().BeTrue();
        (await service.SaveEpgUrlAsync("not a url", CancellationToken.None)).DomainError?.Code.Should().Be("epg.invalid_url");
    }

    [Fact]
    public async Task Should_SaveAndReturnUrl_When_SaveEpgUrlReceivesValidUrl()
    {
        EpgService service = CreateService("<tv></tv>");

        Result result = await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        (await service.GetEpgUrlAsync(CancellationToken.None)).Should().Be(ValidUrl);
    }

    [Fact]
    public async Task Should_ClearUrl_When_SaveEpgUrlReceivesNullOrEmpty()
    {
        EpgService service = CreateService("<tv></tv>");
        await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);

        Result result = await service.SaveEpgUrlAsync(null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        (await service.GetEpgUrlAsync(CancellationToken.None)).Should().BeNull();
        (await service.SaveEpgUrlAsync(string.Empty, CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Should_RefreshFromConfiguredUrl_When_UrlIsSaved()
    {
        EpgGuide guide = CreateGuide();
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(guide);
        EpgService service = CreateService("<tv></tv>");
        await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);

        Result<EpgGuide> result = await service.RefreshAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(guide);
    }

    [Fact]
    public async Task Should_ReturnStoredGuide_When_GetCachedGuideHasNoMemoryCache()
    {
        EpgGuide guide = CreateGuide();
        _guideStore.GetAsync(Arg.Any<CancellationToken>()).Returns(guide);
        EpgService service = CreateService("<tv></tv>");

        EpgGuide? cached = await service.GetCachedGuideAsync(CancellationToken.None);

        cached.Should().Be(guide);
        (await service.GetLastUpdatedAsync(CancellationToken.None)).Should().Be(LoadedAt);
    }

    [Fact]
    public async Task Should_ReturnNullLastUpdated_When_NoGuideIsCached()
    {
        _guideStore.GetAsync(Arg.Any<CancellationToken>()).Returns((EpgGuide?)null);
        EpgService service = CreateService("<tv></tv>");

        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().BeNull();
        (await service.GetLastUpdatedAsync(CancellationToken.None)).Should().BeNull();
    }

    private static EpgGuide CreateGuide()
    {
        var programmes = new Dictionary<string, IReadOnlyList<EpgProgramme>>
        {
            ["news.one"] = new List<EpgProgramme>
            {
                new("news.one", "Evening News", new DateTimeOffset(2026, 12, 9, 18, 30, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero), null, null, null),
            },
        };
        return new EpgGuide(programmes, LoadedAt);
    }

    private EpgService CreateService(string body, HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        var services = new ServiceCollection();
        services.AddHttpClient("Epg").ConfigurePrimaryHttpMessageHandler(() => new FakeHandler(body, statusCode));
        _provider = services.BuildServiceProvider();
        HttpClient client = _provider.GetRequiredService<IHttpClientFactory>().CreateClient("Epg");
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("Epg").Returns(client);
        return new EpgService(
            factory,
            _parser,
            _guideStore,
            new JsonFileStore<string>(Path.Combine(_directory, "epg-url.json")),
            NullLogger<EpgService>.Instance,
            NullLogService.Instance);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly string _body;
        private readonly HttpStatusCode _statusCode;

        public FakeHandler(string body, HttpStatusCode statusCode)
        {
            _body = body;
            _statusCode = statusCode;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/xml"),
            };
            return Task.FromResult(response);
        }
    }
}
