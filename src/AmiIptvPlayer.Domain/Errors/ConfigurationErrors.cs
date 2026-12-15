namespace AmiIptvPlayer.Domain.Errors;

// Errores de importar configuración, en español y sin detalle
// técnico: el fichero puede llevar credenciales y su contenido
// nunca debe salir en un mensaje.
public static class ConfigurationErrors
{
    public static DomainError InvalidFile { get; } = new(
        "configuration.invalid_file",
        "El archivo no es una configuración válida de AmiIptvPlayer.");

    public static DomainError UnsupportedVersion { get; } = new(
        "configuration.unsupported_version",
        "El archivo es de una versión más nueva de AmiIptvPlayer. "
        + "Actualiza la app para importarlo.");
}
