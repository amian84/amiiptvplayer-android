using System.Net;
using System.Text;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Epg;
using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using AmiIptvPlayer.Infrastructure.Epg;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Epg;

// Pauta 69: cada lista guardada tiene su configuración de EPG (por
// defecto o custom, con su URL) y su copia local de la guía. El
// servicio recibe la lista y usa su fuente, su User-Agent y su copia;
// la guía única anterior se aprovecha si es de la fuente de esa lista.
public sealed class EpgServiceTests : IDisposable
{
    private readonly IXmlTvParser _parser = Substitute.For<IXmlTvParser>();
    private readonly IEpgGuideStore _guideStore = Substitute.For<IEpgGuideStore>();
    private readonly ILogService _logService = Substitute.For<ILogService>();
    private ServiceProvider? _provider;
    private FakeHandler? _handler;

    private static readonly DateTimeOffset LoadedAt = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    private const string ValidUrl = "https://example.test/epg.xml";

    // Lista Xtream de ejemplo para la derivación por defecto
    // (pauta 60): credenciales de mentira.
    private static readonly SavedPlaylist XtreamPlaylist = new(
        "xtream",
        "Xtream",
        new Uri("http://servidor.example.test:8080/get.php?username=usuario&password=clave&type=m3u_plus"),
        "Agent",
        30,
        null,
        EpgSourceMode.Default,
        null);

    private const string DerivedUrl =
        "http://servidor.example.test:8080/xmltv.php?username=usuario&password=clave";

    private static SavedPlaylist CustomPlaylist(string id = "custom", string? customUrl = ValidUrl) =>
        new(
            id,
            "Custom",
            new Uri("https://example.test/lista.m3u"),
            "Agent",
            30,
            null,
            EpgSourceMode.Custom,
            customUrl);

    public void Dispose() => _provider?.Dispose();

    [Fact]
    public async Task Should_ReturnNotConfiguredFailure_When_CustomPlaylistHasNoUrl()
    {
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.RefreshAsync(CustomPlaylist(customUrl: null), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Code.Should().Be("epg.not_configured");
        result.DomainError?.Message.Should().Contain("EPG custom no configurada");
        _handler!.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_SaveGuideForThePlaylist_When_CustomRefreshReturnsHttp200()
    {
        EpgGuide guide = CreateGuide();
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(guide);
        EpgService service = CreateService("<tv></tv>");
        SavedPlaylist playlist = CustomPlaylist();

        Result<EpgGuide> result = await service.RefreshAsync(playlist, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ProgrammesByChannel.Should().BeSameAs(guide.ProgrammesByChannel);
        result.Value.SourceHash.Should().Be(EpgSource.ComputeSourceHash(ValidUrl));
        result.Value.SourceHost.Should().Be("example.test");
        await _guideStore.Received(1).SaveAsync(
            playlist.Id,
            Arg.Is<EpgGuide>(saved => saved.SourceHash == EpgSource.ComputeSourceHash(ValidUrl)
                && saved.SourceHost == "example.test"),
            Arg.Any<CancellationToken>());
        (await service.GetCachedGuideAsync(playlist, CancellationToken.None)).Should().Be(result.Value);
        (await service.GetLastUpdatedAsync(playlist, CancellationToken.None)).Should().Be(LoadedAt);
        _handler!.Requests.Should().ContainSingle(uri => uri.AbsoluteUri == ValidUrl);
    }

    [Fact]
    public async Task Should_ReturnDownloadFailed_When_RefreshReturnsHttp404()
    {
        EpgService service = CreateService("<tv></tv>", HttpStatusCode.NotFound);

        Result<EpgGuide> result = await service.RefreshAsync(CustomPlaylist(), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Code.Should().Be("epg.download_failed");
        await _guideStore.DidNotReceive().SaveAsync(Arg.Any<string>(), Arg.Any<EpgGuide>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ReturnInvalidFormat_When_ParserRejectsTheDocument()
    {
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(_ => throw new InvalidDataException("No <tv> root."));
        EpgService service = CreateService("<html></html>");

        Result<EpgGuide> result = await service.RefreshAsync(CustomPlaylist(), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Code.Should().Be("epg.invalid_format");
    }

    [Fact]
    public async Task Should_ReturnInvalidUrlFailure_When_CustomUrlIsInvalid()
    {
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> notUrl = await service.RefreshAsync(CustomPlaylist(customUrl: "not a url"), CancellationToken.None);
        Result<EpgGuide> ftp = await service.RefreshAsync(CustomPlaylist(customUrl: "ftp://example.test/epg.xml"), CancellationToken.None);

        notUrl.IsFailure.Should().BeTrue();
        notUrl.DomainError?.Code.Should().Be("epg.invalid_url");
        ftp.IsFailure.Should().BeTrue();
        _handler!.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_ReturnStoredGuide_When_GetCachedGuideHasNoMemoryCache()
    {
        EpgGuide guide = CreateGuide() with
        {
            SourceHash = EpgSource.ComputeSourceHash(ValidUrl),
            SourceHost = "example.test",
        };
        SavedPlaylist playlist = CustomPlaylist();
        _guideStore.GetAsync(playlist.Id, Arg.Any<CancellationToken>()).Returns(guide);
        EpgService service = CreateService("<tv></tv>");

        EpgGuide? cached = await service.GetCachedGuideAsync(playlist, CancellationToken.None);

        cached.Should().Be(guide);
        (await service.GetLastUpdatedAsync(playlist, CancellationToken.None)).Should().Be(LoadedAt);
    }

    [Fact]
    public async Task Should_IgnoreStoredGuide_When_ItHasNoSourceHash()
    {
        SavedPlaylist playlist = CustomPlaylist();
        _guideStore.GetAsync(playlist.Id, Arg.Any<CancellationToken>()).Returns(CreateGuide());
        EpgService service = CreateService("<tv></tv>");

        (await service.GetCachedGuideAsync(playlist, CancellationToken.None)).Should().BeNull();
        (await service.GetLastUpdatedAsync(playlist, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Should_ReturnNullLastUpdated_When_NoGuideIsCached()
    {
        SavedPlaylist playlist = CustomPlaylist();
        _guideStore.GetAsync(playlist.Id, Arg.Any<CancellationToken>()).Returns((EpgGuide?)null);
        _guideStore.GetLegacyAsync(Arg.Any<CancellationToken>()).Returns((EpgGuide?)null);
        EpgService service = CreateService("<tv></tv>");

        (await service.GetCachedGuideAsync(playlist, CancellationToken.None)).Should().BeNull();
        (await service.GetLastUpdatedAsync(playlist, CancellationToken.None)).Should().BeNull();
    }

    // Pauta 60: en modo por defecto se descarga la guía derivada de la
    // lista y la URL con credenciales no va a ningún log.
    [Fact]
    public async Task Should_DownloadDerivedGuide_When_ModeIsDefaultAndPlaylistIsXtream()
    {
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(CreateGuide());
        var logMessages = new List<string>();
        _logService.When(log => log.LogInfo(Arg.Any<string>(), Arg.Any<string>()))
            .Do(call => logMessages.Add(call.ArgAt<string>(1)));
        _logService.When(log => log.LogWarning(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Exception?>()))
            .Do(call => logMessages.Add(call.ArgAt<string>(1)));
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.RefreshAsync(XtreamPlaylist, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _handler!.Requests.Should().ContainSingle(uri => uri.AbsoluteUri == DerivedUrl);
        result.Value!.SourceHost.Should().Be("servidor.example.test");
        result.Value.SourceHash.Should().Be(EpgSource.ComputeSourceHash(DerivedUrl));
        logMessages.Should().OnlyContain(message =>
            !message.Contains("usuario") && !message.Contains("xmltv.php"));
        (await service.GetCachedGuideAsync(XtreamPlaylist, CancellationToken.None)).Should().Be(result.Value);
    }

    [Fact]
    public async Task Should_NotDownloadAnything_When_DefaultModePlaylistHasNoCredentials()
    {
        var plain = new SavedPlaylist(
            "plain",
            "Plain",
            new Uri("https://example.test/lista.m3u"),
            "Agent",
            30,
            null,
            EpgSourceMode.Default,
            null);
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.RefreshAsync(plain, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.DomainError?.Code.Should().Be(EpgErrors.DefaultNotAvailable.Code);
        result.DomainError?.Message.Should().Contain("EPG por defecto no disponible");
        _handler!.Requests.Should().BeEmpty();
        (await service.GetCachedGuideAsync(plain, CancellationToken.None)).Should().BeNull();
        (await service.GetLastUpdatedAsync(plain, CancellationToken.None)).Should().BeNull();
    }

    // Pauta 69: la configuración es de cada lista: una en custom usa
    // su URL aunque la lista sea Xtream, y otra en por defecto deriva
    // la suya; las copias no se mezclan.
    [Fact]
    public async Task Should_UseEachPlaylistConfiguration_When_PlaylistsHaveDifferentEpgModes()
    {
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(CreateGuide());
        EpgService service = CreateService("<tv></tv>");
        SavedPlaylist custom = XtreamPlaylist with
        {
            Id = "xtream-custom",
            EpgMode = EpgSourceMode.Custom,
            EpgCustomUrl = ValidUrl,
        };

        Result<EpgGuide> customResult = await service.RefreshAsync(custom, CancellationToken.None);
        Result<EpgGuide> defaultResult = await service.RefreshAsync(XtreamPlaylist, CancellationToken.None);

        customResult.IsSuccess.Should().BeTrue();
        defaultResult.IsSuccess.Should().BeTrue();
        _handler!.Requests.Select(uri => uri.AbsoluteUri).Should().Equal(ValidUrl, DerivedUrl);
        (await service.GetCachedGuideAsync(custom, CancellationToken.None))!.SourceHost.Should().Be("example.test");
        (await service.GetCachedGuideAsync(XtreamPlaylist, CancellationToken.None))!.SourceHost.Should().Be("servidor.example.test");
        await _guideStore.Received(1).SaveAsync(custom.Id, Arg.Any<EpgGuide>(), Arg.Any<CancellationToken>());
        await _guideStore.Received(1).SaveAsync(XtreamPlaylist.Id, Arg.Any<EpgGuide>(), Arg.Any<CancellationToken>());
    }

    // Pauta 69: al cambiar el modo de una lista, la copia de la fuente
    // anterior ya no vale para esa lista.
    [Fact]
    public async Task Should_IgnoreCachedGuide_When_PlaylistModeChanges()
    {
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(CreateGuide());
        EpgService service = CreateService("<tv></tv>");
        SavedPlaylist custom = XtreamPlaylist with
        {
            EpgMode = EpgSourceMode.Custom,
            EpgCustomUrl = ValidUrl,
        };
        await service.RefreshAsync(custom, CancellationToken.None);
        (await service.GetCachedGuideAsync(custom, CancellationToken.None)).Should().NotBeNull();

        SavedPlaylist nowDefault = custom with { EpgMode = EpgSourceMode.Default };

        (await service.GetCachedGuideAsync(nowDefault, CancellationToken.None)).Should().BeNull();
        Result<EpgGuide> refreshed = await service.RefreshAsync(nowDefault, CancellationToken.None);
        refreshed.IsSuccess.Should().BeTrue();
        _handler!.Requests[^1].AbsoluteUri.Should().Be(DerivedUrl);
        (await service.GetCachedGuideAsync(nowDefault, CancellationToken.None)).Should().Be(refreshed.Value);
    }

    // Migración pauta 69: la guía única anterior se aprovecha si es de
    // la fuente de la lista que la pide: pasa a su copia y la única se
    // vacía, sin descargar nada.
    [Fact]
    public async Task Should_MigrateLegacyGuide_When_ItIsFromThePlaylistSource()
    {
        EpgGuide legacy = CreateGuide() with
        {
            SourceHash = EpgSource.ComputeSourceHash(ValidUrl),
            SourceHost = "example.test",
        };
        SavedPlaylist playlist = CustomPlaylist();
        _guideStore.GetAsync(playlist.Id, Arg.Any<CancellationToken>()).Returns((EpgGuide?)null);
        _guideStore.GetLegacyAsync(Arg.Any<CancellationToken>()).Returns(legacy);
        EpgService service = CreateService("<tv></tv>");

        EpgGuide? cached = await service.GetCachedGuideAsync(playlist, CancellationToken.None);

        cached.Should().Be(legacy);
        await _guideStore.Received(1).SaveAsync(playlist.Id, legacy, Arg.Any<CancellationToken>());
        await _guideStore.Received(1).ClearLegacyAsync(Arg.Any<CancellationToken>());
        _handler!.Requests.Should().BeEmpty();
    }

    // Y si la guía única es de otra fuente, no se hereda ni se toca.
    [Fact]
    public async Task Should_NotMigrateLegacyGuide_When_ItIsFromAnotherSource()
    {
        EpgGuide legacy = CreateGuide() with
        {
            SourceHash = EpgSource.ComputeSourceHash("https://otra.example.test/epg.xml"),
            SourceHost = "otra.example.test",
        };
        SavedPlaylist playlist = CustomPlaylist();
        _guideStore.GetAsync(playlist.Id, Arg.Any<CancellationToken>()).Returns((EpgGuide?)null);
        _guideStore.GetLegacyAsync(Arg.Any<CancellationToken>()).Returns(legacy);
        EpgService service = CreateService("<tv></tv>");

        (await service.GetCachedGuideAsync(playlist, CancellationToken.None)).Should().BeNull();
        await _guideStore.DidNotReceive().SaveAsync(Arg.Any<string>(), Arg.Any<EpgGuide>(), Arg.Any<CancellationToken>());
        await _guideStore.DidNotReceive().ClearLegacyAsync(Arg.Any<CancellationToken>());
    }

    // Pauta 64: la descarga de la guía lleva el User-Agent configurado
    // en la lista, como la descarga de la lista. Sin él, el servidor
    // Xtream respondía HTTP 401 aunque la misma URL de xmltv.php
    // cargaba en Chrome.
    [Fact]
    public async Task Should_SendPlaylistUserAgent_When_DownloadingDefaultGuide()
    {
        _parser.Parse(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(CreateGuide());
        EpgService service = CreateService("<tv></tv>");

        Result<EpgGuide> result = await service.RefreshAsync(
            XtreamPlaylist with { UserAgent = "MiReproductor/2.0" },
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _handler!.UserAgents.Should().ContainSingle().Which.Should().Be("MiReproductor/2.0");
    }

    // Pauta 64: en custom también va el User-Agent de la lista, y el
    // error de descarga se muestra en español.
    [Fact]
    public async Task Should_SendUserAgentAndSpanishError_When_CustomGuideDownloadFails()
    {
        EpgService service = CreateService("<tv></tv>", HttpStatusCode.Unauthorized);

        Result<EpgGuide> result = await service.RefreshAsync(
            CustomPlaylist() with { UserAgent = "MiReproductor/2.0" },
            CancellationToken.None);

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
