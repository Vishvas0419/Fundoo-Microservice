using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Fundoo.Observability;

public static class SafeLoggingExtensions
{
    public static void LogSanitizedFailure(
        this ILogger logger,
        Exception exception,
        string operation,
        LogLevel level = LogLevel.Error,
        string? traceId = null)
    {
        logger.Log(
            level,
            "Operation {Operation} failed with exception type {ExceptionType}. TraceId: {TraceId}",
            operation,
            exception.GetType().Name,
            traceId ?? Activity.Current?.TraceId.ToString());
    }
}
