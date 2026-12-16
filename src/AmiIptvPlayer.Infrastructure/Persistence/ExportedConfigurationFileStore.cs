using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Fichero de la configuración exportada en la caché privada de la
// app, con nombre fijo: es la única fuente de verdad del nombre y
// la ruta que usan la exportación (escribir y compartir) y el
// borrado al arrancar y al abrir Ajustes (decisión de David del
// 2026-12-16, OQ-2 de la revisión de la PR #5). El contenido es
// sensible y nunca se registra.
public sealed class ExportedConfigurationFileStore : IExportedConfigurationFileStore
{
    public const string FileName = "amiptvplayer-configuracion.json";

    private readonly string _filePath;

    public ExportedConfigurationFileStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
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
        catch (IOException)
        {
            // Best-effort: se reintentará al próximo arranque o al
            // volver a abrir Ajustes.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort: se reintentará al próximo arranque o al
            // volver a abrir Ajustes.
        }

        return Task.CompletedTask;
    }
}
