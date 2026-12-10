namespace AmiIptvPlayer.Application.Ports;

// Registro de diagnóstico del matching EPG: un fichero de texto en el
// almacenamiento local de la app que se puede compartir desde Ajustes.
public interface IEpgDiagnosticsStore
{
    string FilePath { get; }

    Task SaveAsync(string report, CancellationToken cancellationToken);

    Task<string?> ReadAsync(CancellationToken cancellationToken);

    Task<bool> ExistsAsync(CancellationToken cancellationToken);
}
