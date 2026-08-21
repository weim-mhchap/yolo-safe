using System.Diagnostics;

namespace YoloSafe.Server.Middleware;

public sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var stopwatch = Stopwatch.StartNew();
        Exception? failure = null;
        try { await next(context); }
        catch (Exception exception) { failure = exception; throw; }
        finally
        {
            stopwatch.Stop();
            var level = failure is not null || context.Response.StatusCode >= 500 ? LogLevel.Error
                : context.Response.StatusCode >= 400 ? LogLevel.Warning : LogLevel.Information;
            logger.Log(level, failure,
                "HTTP {Method} {Path} completed with {StatusCode} in {ElapsedMs:F1} ms from {RemoteAddress}",
                context.Request.Method, context.Request.Path.Value, context.Response.StatusCode,
                stopwatch.Elapsed.TotalMilliseconds, context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        }
    }
}
