namespace AmiIptvPlayer.Application.Ports;

// Implementación sin efecto del fichero de configuración exportada:
// para los constructores que no reciben un almacén real (tests y
// servicios creados a mano). Guardar y borrar no hacen nada ni
// fallan; la ruta es vacía porque no hay fichero que compartir.
public sealed class NullExportedConfigurationFileStore : IExportedConfigurationFileStore
{
    public static readonly NullExportedConfigurationFileStore Instance = new();

    private NullExportedConfigurationFileStore()
    {
    }

    public string FilePath => string.Empty;

    public Task SaveAsync(string json, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DeleteAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
