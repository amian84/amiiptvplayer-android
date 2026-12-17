using AmiIptvPlayer.Application.Ports;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Fichero de la configuración exportada en la caché privada de la
// app, con nombre fijo: es la única fuente de verdad del nombre y
// la ruta que usan la exportación (escribir y compartir) y el
// borrado al arrancar y al abrir Ajustes (decisión de David del
// 2026-12-16, OQ-2 de la revisión de la PR #5). El contenido es
// sensible y nunca se registra.
public sealed partial class ExportedConfigurationFileStore : IExportedConfigurationFileStore
{
    public const string FileName = "amiptvplayer-configuracion.json";

    private readonly string _filePath;
    private readonly ILogger<ExportedConfigurationFileStore> _logger;

    public ExportedConfigurationFileStore(
        string filePath,
        ILogger<ExportedConfigurationFileStore>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        _logger = logger ?? NullLogger<ExportedConfigurationFileStore>.Instance;
    }

    public string FilePath => _filePath;

    public async Task SaveAsync(string json, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(json);
        string? folder = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
        }

        await File.WriteAllTextAsync(_filePath, json, cancellationToken);
    }

    // Borrado best-effort: si el fichero no existe no pasa nada, y
    // un fallo de E/S no se propaga (ni el arranque ni Ajustes
    // deben romperse ni enseñar error por la limpieza). El token
    // no se honra a propósito: borrar un fichero con credenciales
    // no debe quedar cancelado porque la carga de Ajustes se
    // cancele; el borrado es síncrono y breve.
    public Task DeleteAsync(CancellationToken cancellationToken)
    {
        try
        {
            File.Delete(_filePath);
        }
        catch (IOException ex)
        {
            // Best-effort: se reintentará al próximo arranque o al
            // volver a abrir Ajustes. Queda aviso en el log (sin
            // contenido ni ruta) para que un fallo permanente no
            // deje las credenciales en caché sin rastro.
            LogDeleteFailed(ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogDeleteFailed(ex);
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Failed to delete the exported configuration file from the cache; it will be retried on the next startup or Settings visit.")]
    private partial void LogDeleteFailed(Exception exception);
}
