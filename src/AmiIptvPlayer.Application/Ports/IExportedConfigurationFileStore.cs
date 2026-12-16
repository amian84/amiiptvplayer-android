namespace AmiIptvPlayer.Application.Ports;

// Fichero temporal de la configuración exportada: se escribe en la
// caché privada de la app solo para compartirlo con el Share del
// sistema. Contiene datos sensibles (URLs de lista con posibles
// credenciales y la clave de TMDB), así que no debe quedarse en la
// caché: se borra al arrancar la app y al abrir Ajustes (decisión
// de David del 2026-12-16, OQ-2 de la revisión de la PR #5). El
// borrado es best-effort: nunca lanza ni enseña error, y nunca se
// registra el contenido del fichero.
public interface IExportedConfigurationFileStore
{
    string FilePath { get; }

    Task SaveAsync(string json, CancellationToken cancellationToken);

    Task DeleteAsync(CancellationToken cancellationToken);
}
