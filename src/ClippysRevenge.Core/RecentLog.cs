using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace ClippysRevenge.Core;

public sealed record RecentLogEntry(DateTimeOffset Time, LogLevel Level, string Category, string Message);

public sealed record RecentLogCategoryCount(string Category, int Warnings, int Errors);

public sealed record RecentLogSummary(int Warnings, int Errors, bool Complete,
    IReadOnlyList<RecentLogCategoryCount> ByCategory, IReadOnlyList<RecentLogEntry> Recent);

/// <summary>
/// In-memory ring of the newest Warning-and-above log entries (SPEC 29.4). Messages are scrubbed;
/// an exception contributes its type name only.
/// </summary>
public sealed class RecentLogProvider : ILoggerProvider
{
    public const int DefaultCapacity = 500;

    private readonly Func<IEnumerable<string?>> _secrets;
    private readonly TimeProvider _time;
    private readonly int _capacity;
    private readonly Lock _lock = new();
    private readonly Queue<RecentLogEntry> _buffer = new();
    private DateTimeOffset? _lastEvicted;

    public RecentLogProvider(Func<IEnumerable<string?>>? secrets = null, TimeProvider? time = null, int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _secrets = secrets ?? (static () => []);
        _time = time ?? TimeProvider.System;
        _capacity = capacity;
    }

    public ILogger CreateLogger(string categoryName) => new RecentLogger(this, LogScrubber.ShortCategory(categoryName));

    public IReadOnlyList<RecentLogEntry> Snapshot()
    {
        lock (_lock) return [.. _buffer];
    }

    public RecentLogSummary Summarize(TimeSpan window, int recent)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(recent);
        var now = _time.GetUtcNow();
        var cutoff = now - window;
        RecentLogEntry[] all;
        DateTimeOffset? lastEvicted;
        lock (_lock)
        {
            all = [.. _buffer];
            lastEvicted = _lastEvicted;
        }
        var warnings = 0;
        var errors = 0;
        var counts = new Dictionary<string, (int W, int E)>(StringComparer.Ordinal);
        foreach (var entry in all)
        {
            if (entry.Time < cutoff)
            {
                continue;
            }
            counts.TryGetValue(entry.Category, out var c);
            if (entry.Level == LogLevel.Warning)
            {
                warnings++;
                c.W++;
            }
            else
            {
                errors++;
                c.E++;
            }
            counts[entry.Category] = c;
        }
        var byCategory = counts
            .Select(kv => new RecentLogCategoryCount(kv.Key, kv.Value.W, kv.Value.E))
            .OrderByDescending(x => x.Errors)
            .ThenByDescending(x => x.Warnings)
            .ThenBy(x => x.Category, StringComparer.Ordinal)
            .ToList();
        var newest = all.Reverse().Take(recent).ToList();
        var complete = lastEvicted is null || lastEvicted.Value < cutoff;
        return new RecentLogSummary(warnings, errors, complete, byCategory, newest);
    }

    public void Dispose()
    {
    }

    private void Add(RecentLogEntry entry)
    {
        lock (_lock)
        {
            _buffer.Enqueue(entry);
            while (_buffer.Count > _capacity)
            {
                _lastEvicted = _buffer.Dequeue().Time;
            }
        }
    }

    private sealed class RecentLogger(RecentLogProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => logLevel is LogLevel.Warning or LogLevel.Error or LogLevel.Critical;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            try
            {
                if (!IsEnabled(logLevel) || formatter is null)
                {
                    return;
                }
                // The exception is deliberately not given to the formatter: its message could carry user data.
                var text = formatter(state, null);
                var message = LogScrubber.Clean(text, owner._secrets());
                if (exception is not null)
                {
                    message += " (" + exception.GetType().Name + ")";
                }
                owner.Add(new RecentLogEntry(owner._time.GetUtcNow(), logLevel, category, message));
            }
            catch (Exception)
            {
                // Logging never breaks the app.
            }
        }
    }

    private sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new();

        public void Dispose()
        {
        }
    }
}

public static partial class LogScrubber
{
    public const int MaxChars = 200;
    private const string Removed = "[message removed]";
    private const int TimeoutMs = 100;

    [GeneratedRegex(@"[A-Za-z0-9._%+\-']+@[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)+", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?:https?|ftp|file)://\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"\\\\[^\s\\]+\\\S*", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex UncRegex();

    [GeneratedRegex(@"\b[A-Za-z]:\\\S*", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex DriveRegex();

    [GeneratedRegex(@"(?<!\w)/(?:home|Users|mnt|tmp)/\S*", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex UnixRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex WhitespaceRegex();

    public static string Clean(string? text, IEnumerable<string?> secrets)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }
        try
        {
            var s = LogRedactor.Redact(text, secrets);
            s = EmailRegex().Replace(s, "<email>");
            s = UrlRegex().Replace(s, "<link>");
            s = UncRegex().Replace(s, "<path>");
            s = DriveRegex().Replace(s, "<path>");
            s = UnixRegex().Replace(s, "<path>");
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                sb.Append(char.IsControl(ch) ? ' ' : ch);
            }
            s = WhitespaceRegex().Replace(sb.ToString(), " ").Trim();
            if (s.Length > MaxChars)
            {
                var keep = MaxChars - 1;
                if (char.IsHighSurrogate(s[keep - 1]))
                {
                    keep--;
                }
                s = s[..keep] + "…";
            }
            return s;
        }
        catch (RegexMatchTimeoutException)
        {
            return Removed;
        }
    }

    public static string ShortCategory(string? category)
    {
        if (category is null)
        {
            return "";
        }
        const string core = "ClippysRevenge.Core.";
        const string app = "ClippysRevenge.App.";
        if (category.StartsWith(core, StringComparison.Ordinal))
        {
            return category[core.Length..];
        }
        if (category.StartsWith(app, StringComparison.Ordinal))
        {
            return category[app.Length..];
        }
        return category;
    }
}
