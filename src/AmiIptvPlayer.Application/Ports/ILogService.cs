namespace AmiIptvPlayer.Application.Ports;

// Registro de depuración de la app (pauta 47): líneas con fecha/hora,
// nivel y etiqueta en un fichero de texto compartible, para ver el
// error exacto cuando algo falla en el móvil en lugar de iterar a
// ciegas. Solo escribe cuando está activado (interruptor en Ajustes,
// por defecto desactivado): con él apagado no se escribe nada. El
// servicio nunca lanza: si escribir falla, el error se traga en
// silencio, porque un fallo del log no puede romper la app. Las URLs
// se redactan antes de escribir: las listas pueden llevar credenciales
// en la URL y nunca deben quedar en el fichero.
public interface ILogService
{
    // Ruta completa del fichero de registro (para compartirlo).
    string FilePath { get; }

    bool IsEnabled { get; }

    void SetEnabled(bool enabled);

    void LogInfo(string tag, string message);

    void LogWarning(string tag, string message, Exception? exception = null);

    void LogError(string tag, string message, Exception? exception = null);

    Task<bool> ExistsAsync(CancellationToken cancellationToken);
}
