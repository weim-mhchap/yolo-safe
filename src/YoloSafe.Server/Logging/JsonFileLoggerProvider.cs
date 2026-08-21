using System.Collections;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace YoloSafe.Server.Logging;

public sealed partial class JsonFileLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly string _directory;
    private readonly object _gate = new();
    private IExternalScopeProvider _scopeProvider = new LoggerExternalScopeProvider();
    private StreamWriter? _writer;
    private DateOnly _writerDate;
    private bool _disposed;

    public JsonFileLoggerProvider(string directory, int retentionDays = 30)
    {
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
        CleanupOldLogs(Math.Clamp(retentionDays, 1, 365));
    }

    public ILogger CreateLogger(string categoryName) => new JsonFileLogger(this, categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) =>
        _scopeProvider = scopeProvider ?? new LoggerExternalScopeProvider();

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void Write(string category, LogLevel level, EventId eventId, string message, Exception? exception, object? state)
    {
        var properties = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        AddState(properties, state);
        _scopeProvider.ForEachScope((scope, target) => AddState(target, scope), properties);
        var entry = new Dictionary<string, object?>
        {
            ["timestamp"] = DateTimeOffset.UtcNow,
            ["level"] = level.ToString(),
            ["category"] = category,
            ["eventId"] = eventId.Id,
            ["message"] = Redact(message),
            ["properties"] = properties.ToDictionary(item => item.Key, item => RedactValue(item.Value)),
            ["exceptionType"] = exception?.GetType().FullName,
            ["exception"] = exception is null ? null : Redact(exception.ToString())
        };

        lock (_gate)
        {
            if (_disposed) return;
            EnsureWriter();
            _writer!.WriteLine(JsonSerializer.Serialize(entry));
            _writer.Flush();
        }
    }

    private void EnsureWriter()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (_writer is not null && _writerDate == today) return;
        _writer?.Dispose();
        _writerDate = today;
        var path = Path.Combine(_directory, $"yolo-safe-server-{today:yyyyMMdd}.jsonl");
        _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
    }

    private void CleanupOldLogs(int retentionDays)
    {
        var threshold = DateTime.UtcNow.AddDays(-retentionDays);
        foreach (var path in Directory.EnumerateFiles(_directory, "yolo-safe-server-*.jsonl"))
        {
            try { if (File.GetLastWriteTimeUtc(path) < threshold) File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void AddState(IDictionary<string, object?> target, object? state)
    {
        if (state is IEnumerable<KeyValuePair<string, object?>> values)
        {
            foreach (var item in values)
                if (!item.Key.Equals("{OriginalFormat}", StringComparison.Ordinal)) target[item.Key] = item.Value;
        }
        else if (state is DictionaryEntry entry && entry.Key is string key)
        {
            target[key] = entry.Value;
        }
    }

    private static object? RedactValue(object? value)
    {
        if (value is null) return null;
        if (value is string text) return Redact(text);
        if (value is bool or byte or sbyte or short or ushort or int or uint or long or ulong or
            float or double or decimal or DateTime or DateTimeOffset or Guid) return value;
        if (value is Enum) return value.ToString();

        // ASP.NET logging scopes may contain EndpointMetadataCollection, MethodInfo and other runtime
        // objects that System.Text.Json intentionally refuses to serialize. Log their safe display text
        // instead of allowing diagnostic logging to break the request being diagnosed.
        try { return Redact(value.ToString() ?? value.GetType().Name); }
        catch { return value.GetType().FullName ?? "unprintable"; }
    }

    private static string Redact(string value) =>
        SecretAssignmentRegex().Replace(RtspCredentialRegex().Replace(value, "$1***:***@"), "$1=***");

    [GeneratedRegex("(?i)(rtsp://)([^/@:\\s]+):([^/@\\s]+)@", RegexOptions.CultureInvariant)]
    private static partial Regex RtspCredentialRegex();

    [GeneratedRegex("(?i)(password|passwd|pwd|token|secret|api[_-]?key)\\s*[=:]\\s*[^,;\\s]+", RegexOptions.CultureInvariant)]
    private static partial Regex SecretAssignmentRegex();

    private sealed class JsonFileLogger(JsonFileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => provider._scopeProvider.Push(state);
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) provider.Write(category, logLevel, eventId, formatter(state, exception), exception, state);
        }
    }
}
