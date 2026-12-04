using Microsoft.Data.Sqlite;

namespace ClippysRevenge.Core.Tests;

public class SyncServiceTests : IDisposable
{
    private static readonly DateTimeOffset T0 = ManualTimeProvider.T0;
    private const string A = "a@x.edu";
    private const string B = "b@x.edu";
    private const string C = "c@x.edu";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "clippy-sync-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _time = new();
    private readonly ActivityHub _hub;
    private readonly BalloonCenter _balloons;
    private readonly FakeMailSource _src = new();
    private readonly Settings _settings = new();
    private readonly List<SyncCycleResult> _cycles = [];
    private readonly SemaphoreSlim _cycleSem = new(0);
    private int _consumed;
    private MailboxIndexes? _indexes;
    private SyncService? _svc;

    public SyncServiceTests()
    {
        _hub = new ActivityHub(_time);
        _balloons = new BalloonCenter(_time);
        _settings.IndexedFolders = ["Inbox"];
        _src.Folder("", "Inbox");
    }

    public void Dispose()
    {
        if (_svc is not null)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { _svc.StopAsync(cts.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
        }
        _indexes?.Dispose();
        _hub.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string Id(int i) => "m" + i.ToString("D3");

    private static FakeMail Old(int i) => new(Id(i), T0.AddHours(-(i + 1)), T0.AddHours(-(i + 1)), false, "s");

    private void AddMails(int n, string mailbox = "", string folder = "Inbox", int start = 0)
    {
        _src.Folder(mailbox, folder);
        for (var i = start; i < start + n; i++) _src.Put(mailbox, folder, Old(i));
    }

    private void AddShared(string smtp, bool enabled = true)
    {
        _settings.SharedMailboxes.Add(new SharedMailbox { Smtp = smtp, Enabled = enabled, IndexedFolders = ["Inbox"] });
        _src.Folder(smtp, "Inbox");
    }

    private SyncService Make()
    {
        _indexes = new MailboxIndexes(_dir, _settings.SharedMailboxes.Where(m => m.Enabled).Select(m => m.Smtp));
        _svc = new SyncService(_src, _indexes, () => _settings, _hub, _balloons, _time);
        _svc.CycleFinished += r =>
        {
            lock (_cycles) _cycles.Add(r);
            _cycleSem.Release();
        };
        return _svc;
    }

    private async Task<SyncService> Start()
    {
        var s = Make();
        await s.StartAsync(CancellationToken.None);
        return s;
    }

    private async Task<SyncCycleResult> WaitCycle()
    {
        if (!await _cycleSem.WaitAsync(TimeSpan.FromSeconds(60))) throw new TimeoutException("no cycle finished");
        lock (_cycles) return _cycles[_consumed++];
    }

    private static async Task Settle() => await Task.Delay(250);

    private int CycleCount()
    {
        lock (_cycles) return _cycles.Count;
    }

    private sealed class Gate
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Entered => _entered.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        public async Task Block() { _entered.TrySetResult(); await _release.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken); }
        public void Release() => _release.TrySetResult();
    }

    /// <summary>Blocks the nth call of the method once.</summary>
    private Gate BlockCall(string method, int n)
    {
        var gate = new Gate();
        var seen = 0;
        _src.BeforeCall = async (m, _) =>
        {
            if (m == method && Interlocked.Increment(ref seen) == n) await gate.Block();
        };
        return gate;
    }

    [Fact]
    public async Task Start_RunsFirstCycleImmediately()
    {
        AddMails(3);
        await Start();
        var r = await WaitCycle();
        Assert.False(r.Aborted);
        Assert.Equal(3, _indexes!.For("").Status().TotalEmails);
    }

    [Fact]
    public async Task Order_OwnThenEnabledShared()
    {
        AddShared(A);
        AddShared(B, enabled: false);
        AddShared(C);
        await Start();
        await WaitCycle();
        Assert.Equal(["", A, C], _src.CallsOf("OpenMailboxAsync").Select(c => (string)c.Args[0]!));
        Assert.True(File.Exists(MailboxIndexes.PathFor(_dir, C)));
        Assert.False(File.Exists(MailboxIndexes.PathFor(_dir, B)));
    }

    [Fact]
    public async Task Interval_WaitsThenRuns()
    {
        await Start();
        await WaitCycle();
        _time.Advance(TimeSpan.FromSeconds(299));
        await Settle();
        Assert.Equal(1, CycleCount());
        _time.Advance(TimeSpan.FromSeconds(1));
        await WaitCycle();
    }

    [Fact]
    public async Task SyncNow_WakesAndCoalesces()
    {
        var svc = await Start();
        await WaitCycle();
        svc.SyncNow();
        await WaitCycle();

        var gate = BlockCall("OpenMailboxAsync", 1);
        svc.SyncNow();
        await gate.Entered;
        svc.SyncNow();
        svc.SyncNow();
        svc.SyncNow();
        gate.Release();
        await WaitCycle(); // cycle 3
        await WaitCycle(); // cycle 4, from the collapsed signals
        await Settle();
        Assert.Equal(4, CycleCount());
    }

    [Fact]
    public async Task Pause_StopsAndResumeRuns()
    {
        var svc = await Start();
        await WaitCycle();
        svc.Pause();
        Assert.True(svc.IsPaused);
        Assert.Equal(ActivityState.Paused, _hub.State);
        Assert.True(svc.GetStats().Paused);
        Assert.Null(svc.GetStats().NextSync);
        svc.SyncNow();
        _time.Advance(TimeSpan.FromHours(1));
        await Settle();
        Assert.Equal(1, CycleCount());
        svc.Resume();
        await WaitCycle();
        Assert.NotEqual(ActivityState.Paused, _hub.State);
        Assert.False(svc.IsPaused);
    }

    [Fact]
    public async Task Pause_MidCycle_StopsAtBatchBoundary()
    {
        AddMails(120);
        var gate = BlockCall("ReadAsync", 2);
        var svc = await Start();
        await gate.Entered;
        svc.Pause();
        gate.Release();
        var r = await WaitCycle();
        Assert.True(r.Aborted);
        Assert.Equal(100, _indexes!.For("").Status().TotalEmails);
        Assert.Equal(2, _src.ReadBatches.Count);
        svc.Resume();
        var r2 = await WaitCycle();
        Assert.False(r2.Aborted);
        Assert.Equal(120, _indexes.For("").Status().TotalEmails);
        Assert.Equal(20, _src.ReadBatches[^1]);
    }

    [Fact]
    public async Task SettingsChanged_ReplansFolders()
    {
        var svc = await Start();
        await WaitCycle();
        _src.Folder("", "Archive");
        _settings.IndexedFolders = ["Inbox", "Archive"];
        svc.NotifySettingsChanged();
        await WaitCycle();
        Assert.Contains(_src.CallsOf("GetFolderAsync"), c => (string)c.Args[0]! == "Archive");
    }

    [Fact]
    public async Task Rebuild_Own()
    {
        AddMails(120);
        var svc = await Start();
        await WaitCycle();
        svc.Pause();
        await svc.RebuildAsync("", TestContext.Current.CancellationToken);
        var ix = _indexes!.For("");
        Assert.Equal(0, ix.Status().TotalEmails);
        Assert.Null(ix.GetSyncState(_src.FolderKey("", "Inbox")));
        Assert.Contains(_hub.GetEvents(), e => e.Summary == "index deleted for rebuild" && e.Mailbox == "");
        svc.Resume();
        var r = await WaitCycle();
        Assert.Equal(120, _indexes.For("").Status().TotalEmails);
        Assert.True(r.Mailboxes[0].BackfillFinished);
    }

    [Fact]
    public async Task Rebuild_All_ResetsShared()
    {
        AddMails(5);
        AddShared(A);
        AddMails(4, A);
        var svc = await Start();
        await WaitCycle();
        Assert.Equal(4, _indexes!.For(A).Status().TotalEmails);
        svc.Pause();
        await svc.RebuildAsync("all", TestContext.Current.CancellationToken);
        Assert.Equal(0, _indexes.For("").Status().TotalEmails);
        Assert.Equal(0, _indexes.For(A).Status().TotalEmails);
    }

    [Fact]
    public async Task Rebuild_DuringCycle_CancelsAndWaits()
    {
        AddMails(120);
        var gate = BlockCall("ReadAsync", 1);
        var svc = await Start();
        await gate.Entered;
        var rebuild = svc.RebuildAsync("", TestContext.Current.CancellationToken);
        await Settle();
        Assert.False(rebuild.IsCompleted);
        gate.Release();
        var first = await WaitCycle();
        Assert.True(first.Aborted);
        await rebuild.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.Contains(_hub.GetEvents(), e => e.Summary == "index deleted for rebuild");
        var second = await WaitCycle();
        Assert.True(second.Mailboxes[0].BackfillFinished);
        Assert.Equal(120, _indexes!.For("").Status().TotalEmails);
        // The second cycle started from scratch: its backfill listed up to "now".
        Assert.Equal(T0, _src.CallsOf("ListRangeAsync").Last().Args[2]);
    }

    [Fact]
    public async Task Rebuild_UnknownShared_Throws()
    {
        var svc = await Start();
        await WaitCycle();
        await Assert.ThrowsAsync<ArgumentException>(() => svc.RebuildAsync("x@y.org", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Error_IsolatedPerMailbox()
    {
        AddMails(3);
        AddShared(A);
        AddMails(2, A);
        _src.ThrowOn("ListChangedAsync", 2, new InvalidOperationException("boom"));
        var svc = await Start();
        await WaitCycle();
        Assert.Equal(3, _indexes!.For("").Status().TotalEmails);
        var ev = Assert.Single(_hub.GetEvents(), e => e.Kind == ActivityKind.Error);
        Assert.Equal("sync failed: boom", ev.Summary);
        Assert.Equal(A, ev.Mailbox);
        Assert.Equal(ActivityState.Error, _hub.State);
        Assert.Equal("sync failed for a@…", _hub.Progress.Label);
        svc.SyncNow();
        await WaitCycle();
        Assert.Equal(ActivityState.Idle, _hub.State);
    }

    [Fact]
    public async Task Error_ScopeNotDuplicated()
    {
        AddShared(A);
        AddMails(2, A);
        _src.ThrowOn("ListChangedAsync", 2, new InvalidOperationException("boom"));
        _src.ThrowOn("ListChangedAsync", 4, new InvalidOperationException("boom"));
        var svc = await Start();
        await WaitCycle();
        svc.SyncNow();
        await WaitCycle();
        Assert.Equal(ActivityState.Error, _hub.State);
        svc.SyncNow();
        await WaitCycle();
        Assert.Equal(ActivityState.Idle, _hub.State);
    }

    [Fact]
    public async Task Unavailable_AbortsQuietly()
    {
        var svc = await Start();
        await WaitCycle();
        Assert.Equal(T0, svc.GetStats().LastSync);
        _time.Advance(TimeSpan.FromSeconds(10));
        _src.ThrowOn("OpenMailboxAsync", 2, new MailSourceUnavailableException("gone"));
        svc.SyncNow();
        var r = await WaitCycle();
        Assert.True(r.Aborted);
        Assert.DoesNotContain(_hub.GetEvents(), e => e.Kind == ActivityKind.Error);
        Assert.NotEqual(ActivityState.Error, _hub.State);
        Assert.Equal(T0, svc.GetStats().LastSync);
        svc.SyncNow();
        var r3 = await WaitCycle();
        Assert.False(r3.Aborted);
        Assert.Equal(T0.AddSeconds(10), svc.GetStats().LastSync);
    }

    private int Count(string summary) => _hub.GetEvents().Count(e => e.Summary == summary);

    [Fact]
    public async Task NotMounted_EventOncePerEpisode()
    {
        AddShared(A);
        _src.Box(A).Mounted = false;
        var svc = await Start();
        await WaitCycle();
        svc.SyncNow();
        await WaitCycle();
        Assert.Equal(1, Count("a@x.edu is not in Outlook; skipped"));
        Assert.DoesNotContain(_hub.GetEvents(), e => e.Summary.StartsWith("sync failed", StringComparison.Ordinal));
        Assert.NotEqual(ActivityState.Error, _hub.State);
        _src.Box(A).Mounted = true;
        svc.SyncNow();
        await WaitCycle();
        _src.Box(A).Mounted = false;
        svc.SyncNow();
        await WaitCycle();
        Assert.Equal(2, Count("a@x.edu is not in Outlook; skipped"));
    }

    [Fact]
    public async Task MissingFolder_EventOncePerEpisode()
    {
        _settings.IndexedFolders = ["Inbox", "Nope"];
        var svc = await Start();
        await WaitCycle();
        svc.SyncNow();
        await WaitCycle();
        const string text = "folder \"Nope\" not found; skipped";
        Assert.Equal(1, Count(text));
        _src.Folder("", "Nope");
        svc.SyncNow();
        await WaitCycle();
        _src.Box("").Folders.Remove("Nope");
        svc.SyncNow();
        await WaitCycle();
        Assert.Equal(2, Count(text));
    }

    [Fact]
    public async Task Stats()
    {
        AddMails(3);
        AddShared(A);
        AddMails(2, A);
        var svc = Make();
        Assert.Null(svc.GetStats().LastSync);
        await svc.StartAsync(CancellationToken.None);
        await WaitCycle();
        var s = svc.GetStats();
        Assert.Equal(5, s.EmailCount);
        Assert.Equal(T0, s.LastSync);
        Assert.Equal(T0.AddSeconds(300), s.NextSync);

        var gate = BlockCall("OpenMailboxAsync", 1);
        svc.SyncNow();
        await gate.Entered;
        Assert.Null(svc.GetStats().NextSync);
        gate.Release();
        await WaitCycle();
    }

    [Fact]
    public async Task BackfillBalloon_OncePerMailbox()
    {
        AddMails(120);
        var shown = new List<Balloon>();
        _balloons.Shown += b => { lock (shown) shown.Add(b); };
        var svc = await Start();
        await WaitCycle();
        lock (shown)
            Assert.Equal(["It looks like you're trying to find an email. I finished indexing your mailbox: 120 emails."],
                shown.Select(b => b.Text));
        _time.Advance(TimeSpan.FromMinutes(5));
        svc.SyncNow();
        await WaitCycle();
        lock (shown) Assert.Single(shown);
    }

    [Fact]
    public async Task Stop_CompletesAndCleansUp()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _src.BeforeCall = async (m, ct) =>
        {
            if (m == "OpenMailboxAsync")
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
        };
        var svc = Make();
        await svc.StartAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await svc.StopAsync(cts.Token);
        Assert.Equal(ActivityState.Idle, _hub.State);
    }

    [Fact]
    public async Task Stop_WhilePaused_DisposesPausedScope()
    {
        var svc = await Start();
        await WaitCycle();
        svc.Pause();
        Assert.Equal(ActivityState.Paused, _hub.State);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await svc.StopAsync(cts.Token);
        Assert.Equal(ActivityState.Idle, _hub.State);
    }

    [Fact]
    public async Task SettingsChanged_PurgesWhileOutlookUnavailable()
    {
        _src.Folder("", "Inbox");
        for (var i = 0; i < 3; i++)
        {
            var d = T0.AddMonths(-6).AddHours(-i);
            _src.Put("", "Inbox", new FakeMail(Id(i), d, d, false, "s"));
        }
        var svc = await Start();
        await WaitCycle();
        Assert.Equal(3, _indexes!.For("").Status().TotalEmails);
        Assert.Equal("12", _indexes.For("").GetMeta("retention_months"));

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _src.BeforeCall = async (m, ct) =>
        {
            if (m == "OpenMailboxAsync")
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
        };
        _time.Advance(TimeSpan.FromMinutes(10));
        svc.SyncNow();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        _settings.RetentionMonths = 3;
        svc.NotifySettingsChanged();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && _indexes.For("").GetMeta("retention_months") != "3")
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal("3", _indexes.For("").GetMeta("retention_months"));
        Assert.Equal(0, _indexes.For("").Status().TotalEmails);
    }

    // ---- CycleCompleted (M11.7) ----

    private readonly List<SyncCycleResult> _completed = [];
    private readonly SemaphoreSlim _completedSem = new(0);

    private SyncService MakeWithCompleted(Action<SyncCycleResult>? first = null)
    {
        var s = Make();
        if (first is not null) s.CycleCompleted += first;
        s.CycleCompleted += r =>
        {
            lock (_completed) _completed.Add(r);
            _completedSem.Release();
        };
        return s;
    }

    private int CompletedCount()
    {
        lock (_completed) return _completed.Count;
    }

    [Fact]
    public async Task CycleCompleted_RaisedOncePerNormalCycle()
    {
        AddMails(2);
        await MakeWithCompleted().StartAsync(CancellationToken.None);
        await WaitCycle();
        Assert.True(await _completedSem.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        await Settle();
        Assert.Equal(1, CompletedCount());
        lock (_completed) Assert.False(_completed[0].Aborted);
    }

    [Fact]
    public async Task CycleCompleted_NotRaisedWhenAborted()
    {
        var svc = MakeWithCompleted();
        await svc.StartAsync(CancellationToken.None);
        await WaitCycle();
        Assert.True(await _completedSem.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        _time.Advance(TimeSpan.FromSeconds(10));
        _src.ThrowOn("OpenMailboxAsync", 2, new MailSourceUnavailableException("gone"));
        svc.SyncNow();
        var r = await WaitCycle();
        Assert.True(r.Aborted);
        await Settle();
        Assert.Equal(1, CompletedCount());
    }

    [Fact]
    public async Task CycleCompleted_ThrowingHandlerDoesNotStopOthersOrTheLoop()
    {
        var svc = MakeWithCompleted(_ => throw new InvalidOperationException("boom"));
        await svc.StartAsync(CancellationToken.None);
        await WaitCycle();
        Assert.True(await _completedSem.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        svc.SyncNow();
        await WaitCycle();
        Assert.True(await _completedSem.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        Assert.Equal(2, CompletedCount());
    }

    [Fact]
    public async Task CycleCompleted_NotRaisedWhilePaused()
    {
        var svc = MakeWithCompleted();
        await svc.StartAsync(CancellationToken.None);
        await WaitCycle();
        Assert.True(await _completedSem.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        svc.Pause();
        svc.SyncNow();
        _time.Advance(TimeSpan.FromHours(1));
        await Settle();
        Assert.Equal(1, CompletedCount());
    }

    // ---- OwnSentBackfillCompleted (M16.11) ----

    private void OwnSentSetup(bool withSentFolder = true)
    {
        _settings.IndexedFolders = ["Inbox", "Sent Items"];
        AddMails(2);
        if (withSentFolder) AddMails(2, folder: "Sent Items", start: 10);
    }

    private async Task NextCycle(SyncService svc)
    {
        _time.Advance(TimeSpan.FromSeconds(10));
        svc.SyncNow();
        await WaitCycle();
    }

    [Fact]
    public async Task OwnSent_FlagFalseBeforeFirstCycleTrueAfter()
    {
        OwnSentSetup();
        var svc = Make();
        Assert.False(svc.OwnSentBackfillComplete);
        await svc.StartAsync(CancellationToken.None);
        await WaitCycle();
        Assert.True(svc.OwnSentBackfillComplete);
    }

    [Fact]
    public async Task OwnSent_EventRaisedOnceBeforeCycleCompleted()
    {
        OwnSentSetup();
        var order = new List<string>();
        var svc = Make();
        svc.OwnSentBackfillCompleted += () => { lock (order) order.Add("sent"); };
        svc.CycleCompleted += _ => { lock (order) order.Add("cycle"); };
        await svc.StartAsync(CancellationToken.None);
        await WaitCycle();
        await NextCycle(svc);
        await Settle();
        lock (order) Assert.Equal(["sent", "cycle", "cycle"], order);
    }

    [Fact]
    public async Task OwnSent_SharedMailboxDoesNotRaiseOrChangeFlag()
    {
        OwnSentSetup();
        var count = 0;
        var svc = Make();
        svc.OwnSentBackfillCompleted += () => Interlocked.Increment(ref count);
        await svc.StartAsync(CancellationToken.None);
        await WaitCycle();
        Assert.Equal(1, count);
        await svc.StopAsync(CancellationToken.None);
        _indexes!.Dispose();
        _svc = null;

        _settings.SharedMailboxes.Add(new SharedMailbox { Smtp = A, Enabled = true, IndexedFolders = ["Inbox", "Sent Items"] });
        _src.Folder(A, "Inbox");
        AddMails(2, A, "Sent Items", 30);
        var svc2 = Make();
        svc2.OwnSentBackfillCompleted += () => Interlocked.Increment(ref count);
        await svc2.StartAsync(CancellationToken.None);
        await WaitCycle();
        Assert.Equal(1, count);
        Assert.True(svc2.OwnSentBackfillComplete);
        Assert.Equal(2, _indexes!.For(A).Status().FolderCounts["Sent Items"]);
    }

    [Fact]
    public async Task OwnSent_RebuildResetsOwnFlagOnly()
    {
        OwnSentSetup();
        AddShared(A);
        var count = 0;
        var svc = Make();
        svc.OwnSentBackfillCompleted += () => Interlocked.Increment(ref count);
        await svc.StartAsync(CancellationToken.None);
        await WaitCycle();
        Assert.True(svc.OwnSentBackfillComplete);
        // Pause so no cycle runs between the rebuild and the assertion: RebuildAsync wakes the loop, and a
        // fast cycle would otherwise finish the own Sent backfill again before the flag was checked.
        svc.Pause();
        await svc.RebuildAsync(A, TestContext.Current.CancellationToken);
        Assert.True(svc.OwnSentBackfillComplete);
        await svc.RebuildAsync("", TestContext.Current.CancellationToken);
        Assert.False(svc.OwnSentBackfillComplete);
        svc.Resume();
        // Wait for the flag itself: a cycle that was cancelled by Pause also reports as finished.
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (!svc.OwnSentBackfillComplete || Volatile.Read(ref count) < 2)
        {
            Assert.True(DateTime.UtcNow < end, "The own Sent backfill didn't finish again.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        Assert.Equal(2, Volatile.Read(ref count));
    }

    [Fact]
    public async Task OwnSent_ThrowingHandlerDoesNotAbort()
    {
        OwnSentSetup();
        var count = 0;
        var svc = MakeWithCompleted();
        svc.OwnSentBackfillCompleted += () => throw new InvalidOperationException("boom");
        svc.OwnSentBackfillCompleted += () => Interlocked.Increment(ref count);
        await svc.StartAsync(CancellationToken.None);
        var r = await WaitCycle();
        Assert.False(r.Aborted);
        Assert.True(await _completedSem.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task OwnSent_MissingSentFolder_FlagTrueNoEvent()
    {
        OwnSentSetup(withSentFolder: false);
        var count = 0;
        var svc = Make();
        svc.OwnSentBackfillCompleted += () => Interlocked.Increment(ref count);
        await svc.StartAsync(CancellationToken.None);
        await WaitCycle();
        Assert.True(svc.OwnSentBackfillComplete);
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task Health_TracksErrorClearsOnSuccessAndNotMounted()
    {
        AddMails(2);
        AddShared(A);
        AddMails(2, A);
        _src.ThrowOn("ListChangedAsync", 2, new InvalidOperationException("boom"));
        var svc = await Start();
        await WaitCycle();
        var h = svc.Health();
        Assert.Equal(T0, h.LastCycleEnd);
        Assert.False(h.LastCycleAborted);
        Assert.False(h.Paused);
        var a = Assert.Single(h.Mailboxes, m => m.Mailbox == A);
        Assert.Equal("InvalidOperationException", a.LastErrorType);
        Assert.Equal(T0, a.LastError);
        Assert.Null(Assert.Single(h.Mailboxes, m => m.Mailbox == "").LastErrorType);

        svc.SyncNow();
        await WaitCycle();
        a = Assert.Single(svc.Health().Mailboxes, m => m.Mailbox == A);
        Assert.Null(a.LastErrorType);
        Assert.Null(a.LastError);
        Assert.False(a.NotMounted);

        _src.Box(A).Mounted = false;
        svc.SyncNow();
        await WaitCycle();
        Assert.True(Assert.Single(svc.Health().Mailboxes, m => m.Mailbox == A).NotMounted);
    }

    [Fact]
    public async Task Health_BeforeFirstCycleIsEmpty()
    {
        var svc = Make();
        var h = svc.Health();
        Assert.Null(h.LastCycleEnd);
        Assert.Empty(h.Mailboxes);
        await Task.CompletedTask;
    }
}
