using System.Diagnostics;

namespace YoloSafe.Server.Middleware;

public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-ID";

    public async Task InvokeAsync(HttpContext context)
    {
        var supplied = context.Request.Headers[HeaderName].FirstOrDefault();
        var correlationId = IsValid(supplied) ? supplied! : Guid.NewGuid().ToString("N");
        context.TraceIdentifier = correlationId;
        context.Response.Headers[HeaderName] = correlationId;
        Activity.Current?.SetTag("correlation.id", correlationId);
        using (logger.BeginScope(new Dictionary<string, object?> { ["CorrelationId"] = correlationId }))
            await next(context);
    }

    private static bool IsValid(string? value) =>
        value is { Length: > 0 and <= 64 } && value.All(character => char.IsLetterOrDigit(character) || character is '-' or '_');
}
