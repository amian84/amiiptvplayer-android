using System.Text.RegularExpressions;
using AmiIptvPlayer.Infrastructure.Logging;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Logging;

public sealed class AppLogServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "AmiIptvPlayerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private string LogPath => Path.Combine(_directory, "logs", "app-debug.log");

    private AppLogService CreateService(long maxFileSizeBytes = AppLogService.MaxFileSizeBytes) =>
        new(LogPath, new FixedTimeProvider(), maxFileSizeBytes);

    [Fact]
    public void Should_WriteLine_When_Enabled()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);

        service.LogInfo("Lista", "Lista cargada.");

        string content = File.ReadAllText(LogPath);
        content.Should().Contain("[INFO] [Lista] Lista cargada.");
        Regex.IsMatch(content, @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} \[INFO\]").Should().BeTrue();
    }

    [Fact]
    public void Should_WriteNothing_When_Disabled()
    {
        AppLogService service = CreateService();

        service.LogInfo("Lista", "Lista cargada.");
        service.LogWarning("EPG", "Sin guía.");
        service.LogError("Reproducción", "Fallo.", new InvalidOperationException("boom"));

        File.Exists(LogPath).Should().BeFalse();
    }

    [Fact]
    public void Should_StopWriting_When_DisabledAfterBeingEnabled()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);
        service.LogInfo("Lista", "primera");
        service.SetEnabled(false);

        service.LogInfo("Lista", "segunda");

        string content = File.ReadAllText(LogPath);
        content.Should().Contain("primera").And.NotContain("segunda");
    }

    [Fact]
    public void Should_WriteWarningAndErrorLevels_When_Called()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);

        service.LogWarning("EPG", "Sin guía.");
        service.LogError("Reproducción", "Fallo.", new InvalidOperationException("boom"));

        string content = File.ReadAllText(LogPath);
        content.Should().Contain("[WARNING] [EPG] Sin guía.");
        content.Should().Contain("[ERROR] [Reproducción] Fallo. | InvalidOperationException: boom");
    }

    // Pauta 52: sin el stack trace, el NullReferenceException del
    // primer play a pantalla completa solo dejaba tipo y mensaje y no
    // se podía localizar; ahora la línea trae el rastro completo.
    [Fact]
    public void Should_IncludeStackTrace_When_ExceptionHasOne()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);

        try
        {
            throw new InvalidOperationException("boom");
        }
        catch (InvalidOperationException ex)
        {
            service.LogError("Reproducción", "Fallo.", ex);
        }

        string content = File.ReadAllText(LogPath);
        content.Should().Contain("[ERROR] [Reproducción] Fallo. | InvalidOperationException: boom | Stack: ");
        content.Should().Contain("AppLogServiceTests");
    }

    [Fact]
    public void Should_RedactUrls_When_MessageContainsCredentials()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);

        service.LogInfo("Lista", "Lista en https://usuario:clave@example.test/lista.m3u");

        string content = File.ReadAllText(LogPath);
        content.Should().Contain("Lista en [url]");
        content.Should().NotContain("usuario:clave");
        content.Should().NotContain("example.test");
    }

    [Fact]
    public void Should_RedactUrls_When_ExceptionMessageContainsUrl()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);

        service.LogError("Lista", "Fallo de descarga.", new HttpRequestException("Error en https://usuario:clave@example.test/lista.m3u"));

        string content = File.ReadAllText(LogPath);
        content.Should().Contain("[url]");
        content.Should().NotContain("usuario:clave");
        content.Should().NotContain("example.test");
    }

    [Fact]
    public void Should_KeepNewestLines_When_FileExceedsMaxSize()
    {
        AppLogService service = CreateService(maxFileSizeBytes: 256);
        service.SetEnabled(true);

        for (int i = 1; i <= 10; i++)
        {
            service.LogInfo("Lista", $"mensaje-{i:00}");
        }

        string content = File.ReadAllText(LogPath);
        content.Should().Contain("mensaje-10");
        content.Should().NotContain("mensaje-01");
        new FileInfo(LogPath).Length.Should().BeLessThan(512);
    }

    [Fact]
    public void Should_CreateDirectory_When_FolderDoesNotExist()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);

        service.LogInfo("Lista", "Lista cargada.");

        File.Exists(LogPath).Should().BeTrue();
    }

    [Fact]
    public void Should_NotThrow_When_FileCannotBeWritten()
    {
        Directory.CreateDirectory(_directory);
        var service = new AppLogService(_directory, new FixedTimeProvider());
        service.SetEnabled(true);

        Action act = () => service.LogInfo("Lista", "Lista cargada.");

        act.Should().NotThrow();
    }

    [Fact]
    public async Task Should_ReportExists_When_FileWasWritten()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);
        service.LogInfo("Lista", "Lista cargada.");

        (await service.ExistsAsync(TestContext.Current.CancellationToken)).Should().BeTrue();
    }

    [Fact]
    public async Task Should_ReportMissing_When_NoFileWasWritten()
    {
        AppLogService service = CreateService();

        (await service.ExistsAsync(TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    [Fact]
    public void Should_RedactUppercaseAndRtspUrls_When_MessageContainsThem()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);

        service.LogInfo("Lista", "Fallo HTTPS://usuario:clave@example.com/lista.m3u y rtsp://example.com/stream?password=secreta");

        string content = File.ReadAllText(LogPath);
        content.Should().Contain("[url]");
        content.Should().NotContain("clave");
        content.Should().NotContain("secreta");
        content.Should().NotContain("example.com");
    }

    [Fact]
    public void Should_RedactBareCredentials_When_MessageHasQueryWithoutScheme()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);

        service.LogWarning("EPG", "xmltv.php?username=pepe&password=secreta falló");

        string content = File.ReadAllText(LogPath);
        content.Should().Contain("username=[redacted]");
        content.Should().Contain("password=[redacted]");
        content.Should().NotContain("pepe");
        content.Should().NotContain("secreta");
    }

    [Fact]
    public void Should_SanitizeTagAndIncludeInnerException_When_LoggingError()
    {
        AppLogService service = CreateService();
        service.SetEnabled(true);
        var exception = new InvalidOperationException(
            "externa https://example.com/a?password=secreta",
            new IOException("interna"));

        service.LogError("Etiqueta\ncon salto", "Fallo.", exception);

        string content = File.ReadAllText(LogPath);
        content.Should().Contain("[Etiqueta con salto]");
        content.Should().Contain("InvalidOperationException");
        content.Should().Contain("IOException: interna");
        content.Should().NotContain("secreta");
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
