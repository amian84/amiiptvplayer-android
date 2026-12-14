using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.Infrastructure.Persistence;

// Fichero de texto con el registro de diagnóstico del matching EPG. Cada
// enriquecimiento de la lista lo reescribe entero; el informe está acotado
// por construcción (máx. 50 canales sin match + 10 ejemplos con match) y
// además se trunca a MaxReportLength caracteres.
public sealed class EpgDiagnosticsFileStore : IEpgDiagnosticsStore
{
    public const int MaxReportLength = 64000;

    private readonly string _filePath;

    public EpgDiagnosticsFileStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public string FilePath => _filePath;

    public async Task SaveAsync(string report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        string? folder = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
        }

        string content = report.Length > MaxReportLength ? report[..MaxReportLength] : report;
        await File.WriteAllTextAsync(_filePath, content, cancellationToken);
    }

    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_filePath))
        {
            return null;
        }

        try
        {
            return await File.ReadAllTextAsync(_filePath, cancellationToken);
        }
        catch (IOException ex)
        {
            throw new InvalidDataException("The EPG diagnostics file could not be read.", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InvalidDataException("The EPG diagnostics file could not be read.", ex);
        }
    }

    public Task<bool> ExistsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(File.Exists(_filePath));
    }
}
