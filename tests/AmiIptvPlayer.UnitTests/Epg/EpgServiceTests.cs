using System.Net;
using System.Text;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Epg;
using AmiIptvPlayer.Domain.Errors;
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
    private readonly IAppSettingsStore _appSettingsStore = Substitute.For<IAppSettingsStore>();
    private readonly IPlaylistStore _playlistStore = Substitute.For<IPlaylistStore>();
    private readonly ILogService _logService = Substitute.For<ILogService>();
    private ServiceProvider? _provider;
    private FakeHandler? _handler;
    private EpgSourceMode _mode = IAppSettingsStore.DefaultEpgSourceMode;
    private SavedPlaylist? _activePlaylist;

    private static readonly DateTimeOffset LoadedAt = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    private const string ValidUrl = "https://example.test/epg.xml";

    // Credenciales de ejemplo para la derivación Xtream (pauta 60).
    private static readonly SavedPlaylist XtreamPlaylist = new(
        "xtream",
        "Xtream",
        new Uri("http://servidor.example.test:8080/get.php?username=usuario&password=clave&type=m3u_plus"),
        "Agent",
        30,
        null);

    private const string DerivedUrl =
        "http://servidor.example.test:8080/xmltv.php?username=usuario&password=clave";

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
        _mode = EpgSourceMode.Custom;
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.RefreshAsync(CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Code.Should().Be("epg.not_configured");
        result.DomainError?.Message.Should().Contain("EPG custom no configurada");
        _handler!.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_SaveGuideAndReturnSuccess_When_LoadFromUrlReturnsHttp200()
    {
        _mode = EpgSourceMode.Custom;
        EpgGuide guide = CreateGuide();
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(guide);
        EpgService service = CreateService("<tv></tv>");
        await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);

        Result<EpgGuide> result = await service.LoadFromUrlAsync(ValidUrl, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ProgrammesByChannel.Should().BeSameAs(guide.ProgrammesByChannel);
        result.Value.SourceHash.Should().Be(EpgSource.ComputeSourceHash(ValidUrl));
        result.Value.SourceHost.Should().Be("example.test");
        await _guideStore.Received(1).SaveAsync(
            Arg.Is<EpgGuide>(saved => saved.SourceHash == EpgSource.ComputeSourceHash(ValidUrl)
                && saved.SourceHost == "example.test"),
            Arg.Any<CancellationToken>());
        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().Be(result.Value);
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
        _mode = EpgSourceMode.Custom;
        EpgGuide guide = CreateGuide();
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(guide);
        EpgService service = CreateService("<tv></tv>");
        await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);

        Result<EpgGuide> result = await service.RefreshAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SourceHash.Should().Be(EpgSource.ComputeSourceHash(ValidUrl));
        _handler!.Requests.Should().ContainSingle(uri => uri.AbsoluteUri == ValidUrl);
    }

    [Fact]
    public async Task Should_ReturnStoredGuide_When_GetCachedGuideHasNoMemoryCache()
    {
        _mode = EpgSourceMode.Custom;
        EpgGuide guide = CreateGuide() with
        {
            SourceHash = EpgSource.ComputeSourceHash(ValidUrl),
            SourceHost = "example.test",
        };
        _guideStore.GetAsync(Arg.Any<CancellationToken>()).Returns(guide);
        EpgService service = CreateService("<tv></tv>");
        await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);

        EpgGuide? cached = await service.GetCachedGuideAsync(CancellationToken.None);

        cached.Should().Be(guide);
        (await service.GetLastUpdatedAsync(CancellationToken.None)).Should().Be(LoadedAt);
    }

    [Fact]
    public async Task Should_IgnoreStoredGuide_When_ItHasNoSourceHash()
    {
        _mode = EpgSourceMode.Custom;
        _guideStore.GetAsync(Arg.Any<CancellationToken>()).Returns(CreateGuide());
        EpgService service = CreateService("<tv></tv>");
        await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);

        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().BeNull();
        (await service.GetLastUpdatedAsync(CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Should_ReturnNullLastUpdated_When_NoGuideIsCached()
    {
        _mode = EpgSourceMode.Custom;
        _guideStore.GetAsync(Arg.Any<CancellationToken>()).Returns((EpgGuide?)null);
        EpgService service = CreateService("<tv></tv>");
        await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);

        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().BeNull();
        (await service.GetLastUpdatedAsync(CancellationToken.None)).Should().BeNull();
    }

    // Pauta 60: en modo por defecto se descarga la guía derivada de la
    // lista activa y la URL con credenciales no va a ningún log.
    [Fact]
    public async Task Should_DownloadDerivedGuide_When_ModeIsDefaultAndPlaylistIsXtream()
    {
        _activePlaylist = XtreamPlaylist;
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(CreateGuide());
        var logMessages = new List<string>();
        _logService.When(log => log.LogInfo(Arg.Any<string>(), Arg.Any<string>()))
            .Do(call => logMessages.Add(call.ArgAt<string>(1)));
        _logService.When(log => log.LogWarning(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Exception?>()))
            .Do(call => logMessages.Add(call.ArgAt<string>(1)));
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.RefreshAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _handler!.Requests.Should().ContainSingle(uri => uri.AbsoluteUri == DerivedUrl);
        result.Value!.SourceHost.Should().Be("servidor.example.test");
        result.Value.SourceHash.Should().Be(EpgSource.ComputeSourceHash(DerivedUrl));
        result.Value.SourceHash.Should().NotContain("clave");
        logMessages.Should().OnlyContain(message =>
            !message.Contains("usuario") && !message.Contains("clave") && !message.Contains("xmltv.php"));
        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().Be(result.Value);
    }

    [Fact]
    public async Task Should_NotDownloadAnything_When_DefaultModePlaylistHasNoCredentials()
    {
        _activePlaylist = new SavedPlaylist(
            "plain",
            "Plain",
            new Uri("https://example.test/lista.m3u"),
            "Agent",
            30,
            null);
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.RefreshAsync(CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Code.Should().Be(EpgErrors.DefaultNotAvailable.Code);
        result.DomainError?.Message.Should().Contain("EPG por defecto no disponible");
        _handler!.Requests.Should().BeEmpty();
        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().BeNull();
        (await service.GetLastUpdatedAsync(CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Should_NotDownloadAnything_When_DefaultModeHasNoActivePlaylist()
    {
        _activePlaylist = null;
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.RefreshAsync(CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Code.Should().Be(EpgErrors.DefaultNotAvailable.Code);
        _handler!.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_UseCustomUrl_When_ModeIsCustomAndPlaylistIsXtream()
    {
        _mode = EpgSourceMode.Custom;
        _activePlaylist = XtreamPlaylist;
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(CreateGuide());
        EpgService service = CreateService("<tv></tv>");
        await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);

        Result<EpgGuide> result = await service.RefreshAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _handler!.Requests.Should().ContainSingle(uri => uri.AbsoluteUri == ValidUrl);
    }

    [Fact]
    public async Task Should_IgnoreCachedGuide_When_ModeChanges()
    {
        _mode = EpgSourceMode.Custom;
        _activePlaylist = XtreamPlaylist;
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(CreateGuide());
        EpgService service = CreateService("<tv></tv>");
        await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);
        await service.RefreshAsync(CancellationToken.None);
        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().NotBeNull();

        _mode = EpgSourceMode.Default;

        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().BeNull();
        Result<EpgGuide> refreshed = await service.RefreshAsync(CancellationToken.None);
        refreshed.IsSuccess.Should().BeTrue();
        _handler!.Requests[^1].AbsoluteUri.Should().Be(DerivedUrl);
        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().Be(refreshed.Value);
    }

    [Fact]
    public async Task Should_IgnoreCachedGuide_When_ActivePlaylistChanges()
    {
        _activePlaylist = XtreamPlaylist;
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(CreateGuide());
        EpgService service = CreateService("<tv></tv>");
        await service.RefreshAsync(CancellationToken.None);
        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().NotBeNull();

        _activePlaylist = XtreamPlaylist with
        {
            Id = "other",
            Url = new Uri("http://otro.example.test:9000/get.php?username=usuario&password=clave"),
        };

        (await service.GetCachedGuideAsync(CancellationToken.None)).Should().BeNull();
        Result<EpgGuide> refreshed = await service.RefreshAsync(CancellationToken.None);
        refreshed.IsSuccess.Should().BeTrue();
        _handler!.Requests[^1].Host.Should().Be("otro.example.test");
        _handler.Requests[^1].Port.Should().Be(9000);
    }


    // Pauta 64: la descarga de la guía lleva el User-Agent configurado
    // en la lista activa, como la descarga de la lista. Sin él, el
    // servidor Xtream respondía HTTP 401 aunque la misma URL de
    // xmltv.php cargaba en Chrome.
    [Fact]
    public async Task Should_SendActivePlaylistUserAgent_When_DownloadingDefaultGuide()
    {
        _activePlaylist = XtreamPlaylist with { UserAgent = "MiReproductor/2.0" };
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(CreateGuide());
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.RefreshAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _handler!.UserAgents.Should().ContainSingle().Which.Should().Be("MiReproductor/2.0");
    }

    // Pauta 64: en custom también va el User-Agent de la lista activa,
    // y el error de descarga se muestra en español.
    [Fact]
    public async Task Should_SendUserAgentAndSpanishError_When_CustomGuideDownloadFails()
    {
        _mode = EpgSourceMode.Custom;
        _activePlaylist = XtreamPlaylist with { UserAgent = "MiReproductor/2.0" };
        EpgService service = CreateService("<tv></tv>", HttpStatusCode.Unauthorized);
        await service.SaveEpgUrlAsync(ValidUrl, CancellationToken.None);

        Result<EpgGuide> result = await service.RefreshAsync(CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Message.Should().Be(
            "No se pudo descargar la guía de programación: El servidor respondió HTTP 401.");
        _handler!.UserAgents.Should().ContainSingle().Which.Should().Be("MiReproductor/2.0");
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
        _appSettingsStore.GetEpgSourceModeAsync(Arg.Any<CancellationToken>()).Returns(_ => _mode);
        _playlistStore.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(_ => _activePlaylist);
        _handler = new FakeHandler(body, statusCode);
        var services = new ServiceCollection();
        services.AddHttpClient("Epg").ConfigurePrimaryHttpMessageHandler(() => _handler);
        _provider = services.BuildServiceProvider();
        HttpClient client = _provider.GetRequiredService<IHttpClientFactory>().CreateClient("Epg");
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("Epg").Returns(client);
        return new EpgService(
            factory,
            _parser,
            _guideStore,
            new JsonFileStore<string>(Path.Combine(_directory, "epg-url.json")),
            _appSettingsStore,
            _playlistStore,
            NullLogger<EpgService>.Instance,
            _logService);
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

        public List<Uri> Requests { get; } = [];

        public List<string?> UserAgents { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is not null)
            {
                Requests.Add(request.RequestUri);
            }

            UserAgents.Add(request.Headers.TryGetValues("User-Agent", out IEnumerable<string>? values)
                ? string.Join(" ", values)
                : null);

            var response = new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/xml"),
            };
            return Task.FromResult(response);
        }
    }
}
