using System.Globalization;
using System.Text.Json.Serialization;

namespace ClippysRevenge.Core;

/// <summary>Timestamps of slow and hung COM calls over the last 24 h (SPEC 29.4). Timestamps only.</summary>
public sealed class ComCallStats
{
    public const int MaxEntries = 10_000;
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Queue<DateTimeOffset> _slow = new();
    private readonly Queue<DateTimeOffset> _notResponding = new();

    public ComCallStats(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public void RecordSlow() => Record(_slow);

    public void RecordNotResponding() => Record(_notResponding);

    /// <summary>Counts of entries younger than Window. Thread-safe. Drops older entries.</summary>
    public (int Slow, int NotResponding) Last24Hours()
    {
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            Trim(_slow, now);
            Trim(_notResponding, now);
            return (_slow.Count, _notResponding.Count);
        }
    }

    private void Record(Queue<DateTimeOffset> q)
    {
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            q.Enqueue(now);
            Trim(q, now);
            while (q.Count > MaxEntries) q.Dequeue();
        }
    }

    private static void Trim(Queue<DateTimeOffset> q, DateTimeOffset now)
    {
        while (q.Count > 0 && now - q.Peek() >= Window) q.Dequeue();
    }
}

public sealed record ClippyHealthSources(
    AppVersionInfo Version,
    DateTimeOffset StartedUtc,
    Func<OutlookConnectionState> OutlookState,
    ComCallStats? ComCalls,
    Func<SyncHealth>? Sync,
    MailboxIndexes? Indexes,
    Func<Settings> Settings,
    Func<DraftPassSnapshot?>? LastPass,
    Func<AiSource?>? LastSource,
    RecentLogProvider? RecentLog,
    TimeZoneInfo Zone,
    TimeProvider? Time = null);

public sealed record ClippyHealthDto(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("started")] string Started,
    [property: JsonPropertyName("uptime")] string Uptime,
    [property: JsonPropertyName("uptime_seconds")] long UptimeSeconds,
    [property: JsonPropertyName("outlook")] string Outlook,
    [property: JsonPropertyName("outlook_calls_24h")] ComCallsDto OutlookCalls24h,
    [property: JsonPropertyName("sync")] SyncHealthDto? Sync,
    [property: JsonPropertyName("ai_drafts")] AiDraftsHealthDto? AiDrafts,
    [property: JsonPropertyName("ai_usage")] AiUsageHealthDto? AiUsage,
    [property: JsonPropertyName("log_24h")] LogHealthDto? Log24h);

public sealed record ComCallsDto(
    [property: JsonPropertyName("slow")] int Slow,
    [property: JsonPropertyName("not_responding")] int NotResponding);

public sealed record SyncHealthDto(
    [property: JsonPropertyName("last_cycle")] string? LastCycle,
    [property: JsonPropertyName("last_cycle_aborted")] bool LastCycleAborted,
    [property: JsonPropertyName("paused")] bool Paused,
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("mailboxes")] IReadOnlyList<MailboxHealthDto> Mailboxes);

public sealed record MailboxHealthDto(
    [property: JsonPropertyName("mailbox")] string Mailbox,
    [property: JsonPropertyName("emails")] long? Emails,
    [property: JsonPropertyName("last_sync")] string? LastSync,
    [property: JsonPropertyName("backfill_complete")] bool? BackfillComplete,
    [property: JsonPropertyName("last_error")] string? LastError,
    [property: JsonPropertyName("last_error_type")] string? LastErrorType,
    [property: JsonPropertyName("not_mounted")] bool NotMounted,
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("folders")] IReadOnlyList<FolderHealthDto> Folders);

public sealed record FolderHealthDto(
    [property: JsonPropertyName("folder")] string Folder,
    [property: JsonPropertyName("emails")] long Emails,
    [property: JsonPropertyName("backfill_complete")] bool BackfillComplete,
    [property: JsonPropertyName("last_reconcile")] string? LastReconcile);

public sealed record AiDraftsHealthDto(
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("consent")] bool Consent,
    [property: JsonPropertyName("backend")] string Backend,
    [property: JsonPropertyName("last_source")] string? LastSource,
    [property: JsonPropertyName("last_pass")] LastPassDto? LastPass);

public sealed record LastPassDto(
    [property: JsonPropertyName("at")] string At,
    [property: JsonPropertyName("end")] string End,
    [property: JsonPropertyName("drafted")] int Drafted,
    [property: JsonPropertyName("updated")] int Updated,
    [property: JsonPropertyName("moved")] int Moved,
    [property: JsonPropertyName("kept")] int Kept,
    [property: JsonPropertyName("no_reply")] int NoReply,
    [property: JsonPropertyName("low_confidence")] int LowConfidence,
    [property: JsonPropertyName("skipped")] int Skipped,
    [property: JsonPropertyName("failed")] int Failed,
    [property: JsonPropertyName("calls")] int Calls,
    [property: JsonPropertyName("duration_ms")] long DurationMs);

public sealed record AiUsageHealthDto(
    [property: JsonPropertyName("today")] UsagePeriodDto? Today,
    [property: JsonPropertyName("last_7_days")] UsagePeriodDto? Last7Days,
    [property: JsonPropertyName("error")] string? Error);

public sealed record UsagePeriodDto(
    [property: JsonPropertyName("calls")] int Calls,
    [property: JsonPropertyName("calls_without_token_data")] int CallsWithoutTokenData,
    [property: JsonPropertyName("input")] long Input,
    [property: JsonPropertyName("output")] long Output,
    [property: JsonPropertyName("cache_read")] long CacheRead,
    [property: JsonPropertyName("cache_creation")] long CacheCreation,
    [property: JsonPropertyName("calls_with_cache_read")] int CallsWithCacheRead,
    [property: JsonPropertyName("by_backend")] IReadOnlyList<UsageBackendDto> ByBackend,
    [property: JsonPropertyName("by_kind")] IReadOnlyList<UsageKindDto> ByKind);

public sealed record UsageBackendDto(
    [property: JsonPropertyName("backend")] string Backend,
    [property: JsonPropertyName("calls")] int Calls,
    [property: JsonPropertyName("input")] long Input,
    [property: JsonPropertyName("output")] long Output,
    [property: JsonPropertyName("cache_read")] long CacheRead,
    [property: JsonPropertyName("cache_creation")] long CacheCreation,
    [property: JsonPropertyName("calls_with_cache_read")] int CallsWithCacheRead);

public sealed record UsageKindDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("calls")] int Calls,
    [property: JsonPropertyName("input")] long Input,
    [property: JsonPropertyName("output")] long Output,
    [property: JsonPropertyName("cache_read")] long CacheRead,
    [property: JsonPropertyName("cache_creation")] long CacheCreation,
    [property: JsonPropertyName("calls_with_cache_read")] int CallsWithCacheRead);

public sealed record LogHealthDto(
    [property: JsonPropertyName("warnings")] int Warnings,
    [property: JsonPropertyName("errors")] int Errors,
    [property: JsonPropertyName("complete")] bool Complete,
    [property: JsonPropertyName("by_category")] IReadOnlyList<LogCategoryDto> ByCategory,
    [property: JsonPropertyName("recent")] IReadOnlyList<LogEntryDto> Recent,
    [property: JsonPropertyName("error")] string? Error);

public sealed record LogCategoryDto(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("warnings")] int Warnings,
    [property: JsonPropertyName("errors")] int Errors);

public sealed record LogEntryDto(
    [property: JsonPropertyName("time")] string Time,
    [property: JsonPropertyName("level")] string Level,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("message")] string Message);

public static class ClippyHealthTexts
{
    public const string ToolDescription =
        "Shows how Clippy itself is doing: version and uptime, the Outlook connection (and how many Outlook calls were slow or hung in the last 24 h), the last sync of each mailbox and folder with any sync error, whether AI drafts are on and the result of the last drafting pass, AI usage today and in the last 7 days (calls and tokens incl. prompt-cache reads and writes, by backend and by kind), and warnings and errors from Clippy's log in the last 24 h with the most recent entries. Use it when the user asks whether Clippy works, why something didn't happen, or what AI drafting costs. Contains no mail text.";

    public const int RecentEntries = 10;
}

/// <summary>The snapshot behind clippy_health (SPEC 29.4). No COM, model or network call; no mail text.</summary>
public sealed class ClippyHealth
{
    private readonly ClippyHealthSources _s;
    private readonly TimeProvider _time;

    public ClippyHealth(ClippyHealthSources sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(sources.Version);
        ArgumentNullException.ThrowIfNull(sources.OutlookState);
        ArgumentNullException.ThrowIfNull(sources.Settings);
        ArgumentNullException.ThrowIfNull(sources.Zone);
        _s = sources;
        _time = sources.Time ?? TimeProvider.System;
    }

    /// <summary>Never throws except OperationCanceledException.</summary>
    public ClippyHealthDto Snapshot(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = _time.GetUtcNow();
        var zone = _s.Zone;
        var version = _s.Version.Version.ToString() + (_s.Version.ShortCommit is { } c ? " (" + c + ")" : "");
        var up = now - _s.StartedUtc;
        if (up < TimeSpan.Zero) up = TimeSpan.Zero;
        var uptime = up.ToString(@"d\.hh\:mm\:ss", CultureInfo.InvariantCulture);

        string outlook;
        try
        {
            outlook = _s.OutlookState() switch
            {
                OutlookConnectionState.Available => "available",
                OutlookConnectionState.Unavailable => "unavailable",
                OutlookConnectionState.NotResponding => "not_responding",
                _ => "unknown",
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            outlook = "unknown";
        }

        ComCallsDto calls;
        try
        {
            var (slow, hung) = _s.ComCalls?.Last24Hours() ?? (0, 0);
            calls = new ComCallsDto(slow, hung);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            calls = new ComCallsDto(0, 0);
        }

        ct.ThrowIfCancellationRequested();
        var sync = BuildSync(zone, ct);
        ct.ThrowIfCancellationRequested();
        var drafts = BuildDrafts(zone);
        ct.ThrowIfCancellationRequested();
        var usage = BuildUsage(now, zone);
        ct.ThrowIfCancellationRequested();
        var log = BuildLog(zone);

        return new ClippyHealthDto(version, MailQueries.Iso(_s.StartedUtc, zone), uptime, (long)up.TotalSeconds,
            outlook, calls, sync, drafts, usage, log);
    }

    private SyncHealthDto? BuildSync(TimeZoneInfo zone, CancellationToken ct)
    {
        if (_s.Sync is null || _s.Indexes is null) return null;
        SyncHealth health;
        try
        {
            health = _s.Sync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new SyncHealthDto(null, false, false, ex.GetType().Name, []);
        }

        var byKey = health.Mailboxes.ToDictionary(m => m.Mailbox, StringComparer.Ordinal);
        var list = new List<MailboxHealthDto>();
        IReadOnlyList<string> keys;
        try
        {
            keys = _s.Indexes.Mailboxes;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new SyncHealthDto(Time(health.LastCycleEnd, zone), health.LastCycleAborted, health.Paused,
                ex.GetType().Name, []);
        }
        foreach (var key in keys)
        {
            ct.ThrowIfCancellationRequested();
            byKey.TryGetValue(key, out var h);
            var lastError = h?.LastError is { } le ? MailQueries.Iso(le, zone) : null;
            try
            {
                var ix = _s.Indexes.For(key);
                var status = ix.Status();
                var states = ix.ListSyncStates();
                var folders = states
                    .Select(st =>
                    {
                        var name = st.FolderPath ?? st.FolderKey;
                        status.FolderCounts.TryGetValue(name, out var n);
                        return new FolderHealthDto(name, n, st.BackfillComplete, Time(st.LastReconcile, zone));
                    })
                    .OrderBy(f => f.Folder, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                list.Add(new MailboxHealthDto(key, status.TotalEmails, Time(status.LastSync, zone), status.BackfillComplete,
                    lastError, h?.LastErrorType, h?.NotMounted ?? false, null, folders));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                list.Add(new MailboxHealthDto(key, null, null, null, lastError, h?.LastErrorType, h?.NotMounted ?? false,
                    ex.GetType().Name, []));
            }
        }
        return new SyncHealthDto(Time(health.LastCycleEnd, zone), health.LastCycleAborted, health.Paused, null, list);
    }

    private AiDraftsHealthDto? BuildDrafts(TimeZoneInfo zone)
    {
        if (_s.LastPass is null) return null;
        try
        {
            var ai = _s.Settings().AiDrafting;
            var pass = _s.LastPass();
            LastPassDto? lp = null;
            if (pass is not null)
            {
                var r = pass.Result;
                lp = new LastPassDto(MailQueries.Iso(pass.At, zone), r.End.ToString(), r.Drafted, r.Updated, r.Moved, r.Kept,
                    r.NoReply, r.LowConfidence, r.Skipped, r.Failed, r.ModelCalls, (long)pass.Duration.TotalMilliseconds);
            }
            return new AiDraftsHealthDto(ai.Enabled, ai.HasConsent, ai.Backend.ToString(),
                _s.LastSource?.Invoke()?.ToString(), lp);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private AiUsageHealthDto? BuildUsage(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (_s.Indexes is null) return null;
        try
        {
            var ix = _s.Indexes.For(MailboxIndexes.OwnMailbox);
            var today = Period(ix.AiUsageGroups(AiUsage.LocalMidnightUtc(now, zone)));
            var week = Period(ix.AiUsageGroups(now - TimeSpan.FromDays(7)));
            return new AiUsageHealthDto(today, week, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AiUsageHealthDto(null, null, ex.GetType().Name);
        }
    }

    private static UsagePeriodDto Period(AiUsageBreakdown b) => new(
        b.Totals.Calls, b.Totals.UnknownCalls, b.Totals.Input, b.Totals.Output, b.Totals.CacheRead, b.Totals.CacheCreation,
        b.CallsWithCacheRead,
        [.. b.ByBackend.Select(g => new UsageBackendDto(g.Name, g.Calls, g.Input, g.Output, g.CacheRead, g.CacheCreation, g.CallsWithCacheRead))],
        [.. b.ByKind.Select(g => new UsageKindDto(g.Name, g.Calls, g.Input, g.Output, g.CacheRead, g.CacheCreation, g.CallsWithCacheRead))]);

    private LogHealthDto? BuildLog(TimeZoneInfo zone)
    {
        if (_s.RecentLog is null) return null;
        try
        {
            var sum = _s.RecentLog.Summarize(TimeSpan.FromHours(24), ClippyHealthTexts.RecentEntries);
            return new LogHealthDto(sum.Warnings, sum.Errors, sum.Complete,
                [.. sum.ByCategory.Select(c => new LogCategoryDto(c.Category, c.Warnings, c.Errors))],
                [.. sum.Recent.Select(e => new LogEntryDto(MailQueries.Iso(e.Time, zone), e.Level.ToString(), e.Category, e.Message))],
                null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new LogHealthDto(0, 0, false, [], [], ex.GetType().Name);
        }
    }

    private static string? Time(DateTimeOffset? t, TimeZoneInfo zone) => t is { } v ? MailQueries.Iso(v, zone) : null;
}
