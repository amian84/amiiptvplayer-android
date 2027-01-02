using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Services;

// Owner of fire-and-forget tasks started from page lifecycle methods and
// view-model property-change handlers, which cannot await. The returned task
// never faults: failures are logged and optionally surfaced through onError,
// so a discarded task can never fail silently.
public static partial class SafeFireAndForget
{
    public static async Task RunAsync(Task task, ILogger logger, Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(logger);

        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            LogTaskCancelled(logger);
        }
        catch (Exception ex)
        {
            LogTaskFailed(logger, ex);
            try
            {
                onError?.Invoke(ex);
            }
            catch (Exception onErrorException)
            {
                // Ni el callback de error puede hacer fallar la tarea:
                // el contrato es que RunAsync nunca falla.
                LogTaskFailed(logger, onErrorException);
            }
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = "A fire-and-forget task was cancelled")]
    private static partial void LogTaskCancelled(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "A fire-and-forget task failed")]
    private static partial void LogTaskFailed(ILogger logger, Exception exception);
}
