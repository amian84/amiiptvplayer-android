namespace AmiIptvPlayer.App.Services;

// Compartir y elegir ficheros con la plataforma (Share y
// selector del sistema en móvil; en TV será lo que toque).
// PickFileAsync devuelve el flujo abierto del fichero elegido,
// o null si el usuario cancela; el llamante lo cierra.
public interface IPlatformFileService
{
    Task ShareFileAsync(string title, string path);

    Task<Stream?> PickFileAsync(string title);
}
