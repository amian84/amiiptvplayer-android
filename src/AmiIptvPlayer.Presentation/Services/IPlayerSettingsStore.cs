namespace AmiIptvPlayer.App.Services;

// Ajustes solo del reproductor de esta app (no del núcleo
// compartido): por eso viven aquí y no en IAppSettingsStore,
// que viene del paquete del Core. Lo implementa el mismo
// PreferenceAppSettingsStore de siempre.
public interface IPlayerSettingsStore
{
    // Intervalo del doble toque en el vídeo (avance a la
    // derecha, retroceso a la izquierda), en segundos.
    // Opciones que ofrece Ajustes y defecto (decisión de
    // David del 2027-01-01).
    public static IReadOnlyList<int> SeekIntervalOptions { get; } = [10, 20, 30, 60];

    public const int DefaultSeekIntervalSeconds = 10;

    // Un valor guardado fuera de las opciones (legacy o
    // corrupto) se normaliza al defecto, como el resto de
    // intervalos de Ajustes.
    public static int NormalizeSeekInterval(int seconds) =>
        SeekIntervalOptions.Contains(seconds) ? seconds : DefaultSeekIntervalSeconds;

    Task<int> GetSeekIntervalSecondsAsync(CancellationToken cancellationToken);

    Task SaveSeekIntervalSecondsAsync(int seconds, CancellationToken cancellationToken);
}
