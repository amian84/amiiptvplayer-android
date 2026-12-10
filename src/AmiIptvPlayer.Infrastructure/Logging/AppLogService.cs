using System.Globalization;
using System.Text.RegularExpressions;
using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.Infrastructure.Logging;

// Escritura del registro de depuración (pauta 47): un fichero de texto
// en LocalApplicationData/AmiIptvPlayer/app-debug.log, con una línea por
// evento («2026-12-10 19:37:12.123 +01:00 [INFO] [Arranque] ...»).
// Rotación simple: si el fichero supera MaxFileSizeBytes (1 MB), se
// conserva solo la segunda mitad (las líneas más recientes) antes de
// añadir la nueva. Nunca lanza: cualquier fallo de E/S se traga en
// silencio. Seguridad: toda URL (http/https) se redacta como [url]
// antes de escribir, porque las URLs de las listas pueden llevar
// credenciales y nunca deben quedar en el fichero.
public sealed class AppLogService : ILogService
{
    public const long MaxFileSizeBytes = 1024 * 1024;

    // Una URL con credenciales («https://usuario:clave@host/lista.m3u»)
    // se redacta entera: el patrón empieza en el esquema y llega hasta
    // el primer espacio o carácter de cierre.
    private static readonly Regex UrlPattern = new(
        @"https?://[^\s""'<>]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly object _gate = new();
    private readonly string _filePath;
    private readonly TimeProvider _timeProvider;
    private readonly long _maxFileSizeBytes;
    private bool _enabled;

    public AppLogService(string filePath, TimeProvider timeProvider, long maxFileSizeBytes = MaxFileSizeBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (maxFileSizeBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFileSizeBytes), maxFileSizeBytes, "The maximum log file size must be positive.");
        }

        _filePath = filePath;
        _timeProvider = timeProvider;
        _maxFileSizeBytes = maxFileSizeBytes;
    }

    public string FilePath => _filePath;

    public bool IsEnabled => _enabled;

    public void SetEnabled(bool enabled) => _enabled = enabled;

    public void LogInfo(string tag, string message) => Write("INFO", tag, message, null);

    public void LogWarning(string tag, string message, Exception? exception = null) => Write("WARNING", tag, message, exception);

    public void LogError(string tag, string message, Exception? exception = null) => Write("ERROR", tag, message, exception);

    public Task<bool> ExistsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(File.Exists(_filePath));
    }

    private void Write(string level, string tag, string message, Exception? exception)
    {
        if (!_enabled)
        {
            return;
        }

        try
        {
            string line = FormatLine(level, tag, message, exception);
            lock (_gate)
            {
                RotateIfNeeded();
                string? folder = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                File.AppendAllText(_filePath, line + Environment.NewLine);
            }
        }
        catch (IOException)
        {
            // Un fallo del log no puede romper la app: se traga.
        }
        catch (UnauthorizedAccessException)
        {
            // Un fallo del log no puede romper la app: se traga.
        }
        catch (NotSupportedException)
        {
            // Un fallo del log no puede romper la app: se traga.
        }
        catch (ArgumentException)
        {
            // Un fallo del log no puede romper la app: se traga.
        }
    }

    // Una línea por evento: los saltos de línea del mensaje o de la
    // excepción se convierten en espacios para no romper el formato. La
    // excepción trae también su stack trace (pauta 52): sin él, el
    // NullReferenceException del primer play a pantalla completa solo
    // decía el tipo y el mensaje y no se podía localizar.
    private string FormatLine(string level, string tag, string message, Exception? exception)
    {
        string timestamp = _timeProvider.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
        string text = RedactUrls(SingleLine(message));
        if (exception is not null)
        {
            text += " | " + exception.GetType().Name + ": " + RedactUrls(SingleLine(exception.Message));
            if (!string.IsNullOrWhiteSpace(exception.StackTrace))
            {
                text += " | Stack: " + RedactUrls(SingleLine(exception.StackTrace));
            }
        }

        return $"{timestamp} [{level}] [{tag}] {text}";
    }

    private static string SingleLine(string value) =>
        value.Replace('\r', ' ').Replace('\n', ' ');

    private static string RedactUrls(string value) => UrlPattern.Replace(value, "[url]");

    // Si el fichero supera el máximo, se conserva solo la segunda mitad
    // (las líneas más recientes), desde el primer salto de línea
    // después de la mitad, para no dejar una línea cortada.
    private void RotateIfNeeded()
    {
        var info = new FileInfo(_filePath);
        if (!info.Exists || info.Length <= _maxFileSizeBytes)
        {
            return;
        }

        string content = File.ReadAllText(_filePath);
        int keepFrom = content.Length / 2;
        int newline = content.IndexOf('\n', keepFrom);
        string kept = newline >= 0 ? content[(newline + 1)..] : content[keepFrom..];
        File.WriteAllText(_filePath, kept);
    }
}
