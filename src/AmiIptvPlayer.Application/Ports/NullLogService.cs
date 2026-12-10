namespace AmiIptvPlayer.Application.Ports;

// Implementación sin efecto del registro de depuración: para los
// constructores que no reciben un ILogService real (tests y servicios
// creados a mano). Las llamadas no escriben nada ni fallan.
public sealed class NullLogService : ILogService
{
    public static readonly NullLogService Instance = new();

    private NullLogService()
    {
    }

    public string FilePath => string.Empty;

    public bool IsEnabled => false;

    public void SetEnabled(bool enabled)
    {
    }

    public void LogInfo(string tag, string message)
    {
    }

    public void LogWarning(string tag, string message, Exception? exception = null)
    {
    }

    public void LogError(string tag, string message, Exception? exception = null)
    {
    }

    public Task<bool> ExistsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }
}
