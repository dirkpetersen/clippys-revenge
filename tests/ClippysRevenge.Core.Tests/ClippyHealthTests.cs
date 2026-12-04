using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ClippysRevenge.Core.Tests;

public class ClippyHealthTests : IDisposable
{
    private const string Shared = "shared@x.edu";
    private static readonly DateTimeOffset T0 = ManualTimeProvider.T0;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "clippy-health-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _time = new();
    private readonly Settings _settings = new();
    private MailboxIndexes? _indexes;

    public void Dispose()
    {
        _indexes?.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MailboxIndexes Ix() => _indexes ??= new MailboxIndexes(_dir, [Shared]);

    private static AppVersionInfo Ver(string v, string? commit = null) =>
        new(SemVersion.TryParse(v, out var sv) ? sv : throw new InvalidOperationException(), commit);

    private ClippyHealthSources Src(
        AppVersionInfo? version = null, DateTimeOffset? started = null, Func<OutlookConnectionState>? outlook = null,
        ComCallStats? calls = null, Func<SyncHealth>? sync = null, MailboxIndexes? indexes = null,
        Func<DraftPassSnapshot?>? lastPass = null, Func<AiSource?>? lastSource = null, RecentLogProvider? log = null) =>
        new(version ?? Ver("0.1.5"), started ?? T0, outlook ?? (() => OutlookConnectionState.Available), calls, sync, indexes,
            () => _settings, lastPass, lastSource, log, TimeZoneInfo.Utc, _time);

    private ClippyHealthDto Snap(ClippyHealthSources s) => new ClippyHealth(s).Snapshot(Ct);

    private static IndexedEmail Mail(string id, string folder) => new()
    {
        EntryId = id,
        Folder = folder,
        Subject = "s",
        SenderName = "Ann",
        SenderEmail = "ann@contoso.example",
        To = "me@example.org",
        Body = "b",
        ConversationTopic = "t",
        InternetMessageId = "<" + id + "@x>",
        EventTime = T0.AddHours(-1),
        Attachments = [],
    };

    [Fact]
    public void ComCallStats_CountsWindowAndCap()
    {
        var t = new ManualTimeProvider();
        var s = new ComCallStats(t);
        s.RecordSlow();
        s.RecordSlow();
        t.Advance(TimeSpan.FromHours(25));
        s.RecordSlow();
        s.RecordSlow();
        s.RecordSlow();
        s.RecordNotResponding();
        Assert.Equal((3, 1), s.Last24Hours());

        var big = new ComCallStats(new ManualTimeProvider());
        for (var i = 0; i < ComCallStats.MaxEntries + 50; i++) big.RecordSlow();
        Assert.Equal(ComCallStats.MaxEntries, big.Last24Hours().Slow);
    }

    [Fact]
    public void VersionAndUptime()
    {
        var d = Snap(Src(version: Ver("0.1.5", "abcdef123"), started: T0 - new TimeSpan(2, 15, 7)));
        Assert.Equal("0.1.5 (abcdef1)", d.Version);
        Assert.Equal("0.02:15:07", d.Uptime);
        Assert.Equal(8107, d.UptimeSeconds);
        Assert.Equal("2026-06-15T09:44:53+00:00", d.Started);
        Assert.Equal("0.1.5", Snap(Src(version: Ver("0.1.5"))).Version);
    }

    [Theory]
    [InlineData(OutlookConnectionState.Unknown, "unknown")]
    [InlineData(OutlookConnectionState.Available, "available")]
    [InlineData(OutlookConnectionState.Unavailable, "unavailable")]
    [InlineData(OutlookConnectionState.NotResponding, "not_responding")]
    public void OutlookStateMaps(OutlookConnectionState state, string text) =>
        Assert.Equal(text, Snap(Src(outlook: () => state)).Outlook);

    [Fact]
    public void CallsFromStatsOrZero()
    {
        Assert.Equal(new ComCallsDto(0, 0), Snap(Src()).OutlookCalls24h);
        var s = new ComCallStats(_time);
        s.RecordSlow();
        s.RecordNotResponding();
        s.RecordNotResponding();
        Assert.Equal(new ComCallsDto(1, 2), Snap(Src(calls: s)).OutlookCalls24h);
    }

    [Fact]
    public void Sync_NullWithoutServiceOrIndex()
    {
        Assert.Null(Snap(Src()).Sync);
        Assert.Null(Snap(Src(sync: () => new SyncHealth(null, false, false, []))).Sync);
        Assert.Null(Snap(Src(indexes: Ix())).Sync);
    }

    [Fact]
    public void Sync_MailboxesAndFolders()
    {
        var ix = Ix();
        ix.For("").UpsertBatch([Mail("1", "Inbox"), Mail("2", "Inbox"), Mail("3", "Archive")]);
        ix.For("").SetSyncState(new SyncState("inbox", "Inbox", null, null, T0.AddMinutes(-5), true));
        ix.For("").SetSyncState(new SyncState("archive", "Archive", null, null, null, false));
        ix.For(Shared).UpsertBatch([Mail("9", "Inbox")]);
        var err = T0.AddMinutes(-2);
        var health = new SyncHealth(T0.AddMinutes(-1), false, true,
        [
            new MailboxSyncHealth("", null, null, false),
            new MailboxSyncHealth(Shared, err, "NullReferenceException", true),
        ]);

        var d = Snap(Src(sync: () => health, indexes: ix)).Sync!;
        Assert.Equal("2026-06-15T11:59:00+00:00", d.LastCycle);
        Assert.False(d.LastCycleAborted);
        Assert.True(d.Paused);
        Assert.Null(d.Error);
        Assert.Equal(ix.Mailboxes, d.Mailboxes.Select(m => m.Mailbox));
        var own = d.Mailboxes[0];
        Assert.Equal(3, own.Emails);
        Assert.Null(own.LastErrorType);
        Assert.Equal(["Archive", "Inbox"], own.Folders.Select(f => f.Folder));
        Assert.Equal([1L, 2L], own.Folders.Select(f => f.Emails));
        Assert.True(own.Folders[1].BackfillComplete);
        Assert.Equal("2026-06-15T11:55:00+00:00", own.Folders[1].LastReconcile);
        var sh = Assert.Single(d.Mailboxes, m => m.Mailbox == Shared);
        Assert.Equal("NullReferenceException", sh.LastErrorType);
        Assert.Equal("2026-06-15T11:58:00+00:00", sh.LastError);
        Assert.True(sh.NotMounted);
        Assert.Equal(1, sh.Emails);
    }

    [Fact]
    public void Sync_DelegateThrows_OtherSectionsFilled()
    {
        var d = Snap(Src(sync: () => throw new InvalidOperationException("x"), indexes: Ix()));
        Assert.Equal("InvalidOperationException", d.Sync!.Error);
        Assert.Empty(d.Sync.Mailboxes);
        Assert.NotNull(d.AiUsage);
        Assert.Equal("available", d.Outlook);
    }

    [Fact]
    public void AiDrafts_NullOrFilled()
    {
        Assert.Null(Snap(Src()).AiDrafts);
        _settings.AiDrafting.Enabled = true;
        var snap = new DraftPassSnapshot(T0, new DraftPassResult(DraftPassEnd.Completed, 1, 2, 3, 5, 6, 7, 8, 9, 10),
            TimeSpan.FromSeconds(41));
        var d = Snap(Src(lastPass: () => snap, lastSource: () => AiSource.SavedKey)).AiDrafts!;
        Assert.True(d.Enabled);
        Assert.Equal(_settings.AiDrafting.HasConsent, d.Consent);
        Assert.Equal("Auto", d.Backend);
        Assert.Equal("SavedKey", d.LastSource);
        var p = d.LastPass!;
        Assert.Equal(("Completed", 1, 8, 9, 10, 2, 3, 5, 6, 7, 41000L),
            (p.End, p.Drafted, p.Updated, p.Moved, p.Kept, p.NoReply, p.LowConfidence, p.Skipped, p.Failed, p.Calls, p.DurationMs));

        var none = Snap(Src(lastPass: () => null)).AiDrafts!;
        Assert.Null(none.LastPass);
        Assert.Null(none.LastSource);
    }

    [Fact]
    public void AiUsage_TodayAndWeek()
    {
        var ix = Ix();
        var own = ix.For("");
        own.AddAiCall(T0.AddHours(-1), ModelCallKind.Draft, "api", true, new TokenUsage(100, 10, 0, 50));
        own.AddAiCall(T0.AddHours(-2), ModelCallKind.Draft, "api", true, new TokenUsage(20, 5, 1200, 0));
        own.AddAiCall(T0.AddDays(-3), ModelCallKind.Style, "cli", true, null);
        own.AddAiCall(T0.AddDays(-8), ModelCallKind.Draft, "api", true, new TokenUsage(1, 1, 1, 1));

        var u = Snap(Src(indexes: ix)).AiUsage!;
        Assert.Null(u.Error);
        var t = u.Today!;
        Assert.Equal((2, 0, 120L, 15L, 1200L, 50L, 1), (t.Calls, t.CallsWithoutTokenData, t.Input, t.Output, t.CacheRead, t.CacheCreation, t.CallsWithCacheRead));
        Assert.Equal(["api"], t.ByBackend.Select(b => b.Backend));
        Assert.Equal(["draft"], t.ByKind.Select(k => k.Kind));
        Assert.Equal(1200, t.ByBackend[0].CacheRead);
        var w = u.Last7Days!;
        Assert.Equal(3, w.Calls);
        Assert.Equal(1, w.CallsWithoutTokenData);
        Assert.Equal(["api", "cli"], w.ByBackend.Select(b => b.Backend));
        Assert.Equal(["draft", "style"], w.ByKind.Select(k => k.Kind));
    }

    [Fact]
    public void AiUsage_NullWithoutIndex_ErrorOnFailure()
    {
        Assert.Null(Snap(Src()).AiUsage);
        var ix = Ix();
        ix.Dispose();
        _indexes = null;
        var d = Snap(Src(indexes: ix)).AiUsage!;
        Assert.Null(d.Today);
        Assert.Null(d.Last7Days);
        Assert.NotNull(d.Error);
    }

    [Fact]
    public void Log_SummaryAndNull()
    {
        Assert.Null(Snap(Src()).Log24h);
        using var p = new RecentLogProvider(time: _time);
        var l = p.CreateLogger("ClippysRevenge.Core.SyncService");
        l.LogError("e1");
        l.LogWarning("w1");
        for (var i = 0; i < 12; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            p.CreateLogger("Other").LogWarning("o{N}", i);
        }
        var d = Snap(Src(log: p)).Log24h!;
        Assert.Equal(13, d.Warnings);
        Assert.Equal(1, d.Errors);
        Assert.True(d.Complete);
        Assert.Equal("SyncService", d.ByCategory[0].Category);
        Assert.Equal(ClippyHealthTexts.RecentEntries, d.Recent.Count);
        Assert.Equal("o11", d.Recent[0].Message);
        Assert.Equal("Warning", d.Recent[0].Level);
    }

    [Fact]
    public void Json_ContainsEveryKey()
    {
        var ix = Ix();
        ix.For("").UpsertBatch([Mail("1", "Inbox")]);
        ix.For("").SetSyncState(new SyncState("inbox", "Inbox", null, null, T0, true));
        using var p = new RecentLogProvider(time: _time);
        p.CreateLogger("X").LogError("boom");
        var snap = new DraftPassSnapshot(T0, new DraftPassResult(DraftPassEnd.Completed, 1, 0, 0, 0, 0, 0), TimeSpan.Zero);
        ix.For("").AddAiCall(T0, ModelCallKind.Draft, "api", true, new TokenUsage(1, 1, 1, 1));
        var d = Snap(Src(calls: new ComCallStats(_time), sync: () => new SyncHealth(T0, false, false,
            [new MailboxSyncHealth("", null, null, false)]), indexes: ix, lastPass: () => snap,
            lastSource: () => AiSource.SavedKey, log: p));
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(d));
        var root = doc.RootElement;
        Keys(root, "version", "started", "uptime", "uptime_seconds", "outlook", "outlook_calls_24h", "sync", "ai_drafts",
            "ai_usage", "log_24h");
        Keys(root.GetProperty("outlook_calls_24h"), "slow", "not_responding");
        var sync = root.GetProperty("sync");
        Keys(sync, "last_cycle", "last_cycle_aborted", "paused", "error", "mailboxes");
        var mb = sync.GetProperty("mailboxes")[0];
        Keys(mb, "mailbox", "emails", "last_sync", "backfill_complete", "last_error", "last_error_type", "not_mounted", "error",
            "folders");
        Keys(mb.GetProperty("folders")[0], "folder", "emails", "backfill_complete", "last_reconcile");
        var ai = root.GetProperty("ai_drafts");
        Keys(ai, "enabled", "consent", "backend", "last_source", "last_pass");
        Keys(ai.GetProperty("last_pass"), "at", "end", "drafted", "updated", "moved", "kept", "no_reply", "low_confidence",
            "skipped", "failed", "calls", "duration_ms");
        var usage = root.GetProperty("ai_usage");
        Keys(usage, "today", "last_7_days", "error");
        var today = usage.GetProperty("today");
        Keys(today, "calls", "calls_without_token_data", "input", "output", "cache_read", "cache_creation",
            "calls_with_cache_read", "by_backend", "by_kind");
        Keys(today.GetProperty("by_backend")[0], "backend", "calls", "input", "output", "cache_read", "cache_creation",
            "calls_with_cache_read");
        Keys(today.GetProperty("by_kind")[0], "kind", "calls", "input", "output", "cache_read", "cache_creation",
            "calls_with_cache_read");
        var log = root.GetProperty("log_24h");
        Keys(log, "warnings", "errors", "complete", "by_category", "recent", "error");
        Keys(log.GetProperty("by_category")[0], "category", "warnings", "errors");
        Keys(log.GetProperty("recent")[0], "time", "level", "category", "message");
    }

    private static void Keys(JsonElement e, params string[] keys)
    {
        foreach (var k in keys) Assert.True(e.TryGetProperty(k, out _), "missing key " + k);
    }

    [Fact]
    public void Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => new ClippyHealth(Src()).Snapshot(cts.Token));
    }

    [Fact]
    public void Ctor_RejectsNulls()
    {
        Assert.Throws<ArgumentNullException>(() => new ClippyHealth(null!));
        Assert.Throws<ArgumentNullException>(() => new ClippyHealth(Src() with { Version = null! }));
        Assert.Throws<ArgumentNullException>(() => new ClippyHealth(Src() with { OutlookState = null! }));
        Assert.Throws<ArgumentNullException>(() => new ClippyHealth(Src() with { Settings = null! }));
        Assert.Throws<ArgumentNullException>(() => new ClippyHealth(Src() with { Zone = null! }));
    }
}
