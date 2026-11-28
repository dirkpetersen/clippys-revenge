using ClippysRevenge.Core;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ClippysRevenge.Core.Tests;

public sealed class ZoneDirectoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "clippy-zdir-" + Guid.NewGuid().ToString("N"));
    private string DbFile => Path.Combine(_dir, "index.db");
    private readonly FakeSource _src = new();
    private readonly CapturingLogger _log = new();
    private EmailIndex? _ix;

    private static readonly DateTimeOffset Jan = DateTimeOffset.Parse("2026-01-10T10:00:00Z");
    private static readonly DateTimeOffset Feb = DateTimeOffset.Parse("2026-02-10T10:00:00Z");
    private static readonly DateTimeOffset Jul = DateTimeOffset.Parse("2026-07-10T10:00:00Z");
    private static readonly DateTimeOffset Aug = DateTimeOffset.Parse("2026-08-10T10:00:00Z");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Lines.Add(logLevel + "|" + formatter(state, exception));
    }

    private sealed class FakeSource : IDateOffsetSource
    {
        public Dictionary<string, int?> Offsets { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(IReadOnlyList<ZoneSampleItem> Items, WorkPriority Priority)> Calls { get; } = [];
        public Exception? Throw { get; set; }
        public Func<int, IReadOnlyList<int?>>? Override { get; set; }
        public int Total => Calls.Sum(c => c.Items.Count);

        public Task<IReadOnlyList<int?>> ReadDateOffsetsAsync(IReadOnlyList<ZoneSampleItem> items, WorkPriority priority,
            CancellationToken ct)
        {
            Calls.Add((items, priority));
            if (Throw is not null) throw Throw;
            if (Override is not null) return Task.FromResult(Override(items.Count));
            IReadOnlyList<int?> r = items.Select(i => Offsets.TryGetValue(i.EntryId, out var o) ? o : null).ToList();
            return Task.FromResult(r);
        }
    }

    private EmailIndex Ix => _ix ??= new EmailIndex(DbFile);

    private ZoneDirectory Dir(bool withSource = true) =>
        new(() => Ix, withSource ? _src : null, logger: _log);

    private void Add(string id, string sender, DateTimeOffset time, int? offset = null)
    {
        Ix.UpsertBatch([new IndexedEmail
        {
            EntryId = id, Folder = "Inbox", Subject = "s", SenderEmail = sender, EventTime = time, Attachments = [],
        }]);
        if (offset is { } o) _src.Offsets[id] = o;
    }

    private void AddMany(string domain, int n, int? offset = null)
    {
        for (var i = 0; i < n; i++)
            Add($"{domain}-{i}", $"p{i}@{domain}", Jan.AddDays(i), offset);
    }

    private void AddLosAngeles(string domain)
    {
        Add(domain + "-j", "a@" + domain, Jan, -480);
        Add(domain + "-f", "a@" + domain, Feb, -480);
        Add(domain + "-l", "a@" + domain, Jul, -420);
        Add(domain + "-a", "a@" + domain, Aug, -420);
    }

    private static Task<IReadOnlyList<AttendeeZone>> Resolve(ZoneDirectory d, params string[] emails) =>
        d.ResolveAsync(emails, WorkPriority.Interactive, CancellationToken.None);

    private long Count(string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DbFile }.ToString());
        c.Open();
        return c.ExecuteScalar<long>(sql);
    }

    [Fact]
    public async Task No_index_uses_country_table()
    {
        var d = new ZoneDirectory(() => null, null, logger: _log);
        var r = await Resolve(d, "bob@acme.de", "bob@acme.com", "not-an-address");
        Assert.Equal(new AttendeeZone("bob@acme.de", "acme.de", "Europe/Berlin", ZoneSource.Tld), r[0]);
        Assert.Equal(new AttendeeZone("bob@acme.com", "acme.com", null, ZoneSource.None), r[1]);
        Assert.Equal(new AttendeeZone("not-an-address", "", null, ZoneSource.None), r[2]);
    }

    [Fact]
    public async Task User_row_beats_everything()
    {
        AddLosAngeles("acme.de");
        var d = Dir();
        Assert.True(d.SetUserZone("acme.de", "Asia/Tokyo"));
        var r = await Resolve(d, "bob@acme.de");
        Assert.Equal("Asia/Tokyo", r[0].ZoneId);
        Assert.Equal(ZoneSource.User, r[0].Source);
        Assert.Empty(_src.Calls);
        Assert.Equal(ZoneSource.User, d.Lookup("acme.de").Source);
    }

    [Fact]
    public async Task Headers_are_learned_and_stored()
    {
        AddLosAngeles("acme.com");
        var d = Dir();
        var r = await d.ResolveAsync(["bob@acme.com"], WorkPriority.Background, CancellationToken.None);
        Assert.Equal("America/Los_Angeles", r[0].ZoneId);
        Assert.Equal(ZoneSource.Headers, r[0].Source);
        var row = Ix.GetDomainZone("acme.com");
        Assert.Equal("headers", row!.Source);
        Assert.Equal(4, row.Samples);
        var call = Assert.Single(_src.Calls);
        Assert.Equal(4, call.Items.Count);
        Assert.Equal(WorkPriority.Background, call.Priority);

        var again = await Resolve(d, "bob@acme.com");
        Assert.Equal(ZoneSource.Headers, again[0].Source);
        Assert.Single(_src.Calls);
    }

    [Fact]
    public async Task Budgets_per_domain_and_per_call()
    {
        AddMany("a.com", 10);
        AddMany("b.com", 10);
        AddMany("c.com", 10);
        await Resolve(Dir(), "x@a.com", "x@b.com", "x@c.com");
        Assert.Equal(2, _src.Calls.Count);
        Assert.All(_src.Calls, c => Assert.Equal(6, c.Items.Count));
        Assert.Equal(0, Count("SELECT COUNT(*) FROM domain_zone_obs WHERE domain = 'c.com'"));
    }

    [Fact]
    public async Task Checked_cap_limits_reads()
    {
        AddMany("a.com", 32);
        var first = Ix.ZoneSampleCandidates("a.com").Take(22).Select(c => new ZoneObservationWrite(c.EntryId, "a.com", 0)).ToList();
        Ix.RecordZoneObservations(first);
        await Resolve(Dir(), "x@a.com");
        Assert.Equal(2, _src.Total);
    }

    [Fact]
    public async Task Stop_rules()
    {
        AddMany("a.com", 12, -480);
        Ix.RecordZoneObservations(Ix.ZoneSampleCandidates("a.com").Take(8)
            .Select(c => new ZoneObservationWrite(c.EntryId, "a.com", -480)).ToList());
        await Resolve(Dir(), "x@a.com");
        Assert.Empty(_src.Calls);

        AddMany("b.com", 30);
        Ix.RecordZoneObservations(Ix.ZoneSampleCandidates("b.com").Take(24)
            .Select(c => new ZoneObservationWrite(c.EntryId, "b.com", 0)).ToList());
        var r = await Resolve(Dir(), "x@b.com");
        Assert.Empty(_src.Calls);
        Assert.Equal(ZoneSource.None, r[0].Source);
    }

    [Fact]
    public async Task Nulls_are_recorded_and_not_offered_again()
    {
        Add("n1", "a@acme.com", Jan);
        Add("n2", "a@acme.com", Feb);
        var d = Dir();
        await Resolve(d, "a@acme.com");
        Assert.Equal(2, Count("SELECT COUNT(*) FROM domain_zone_obs WHERE offset_minutes IS NULL"));
        Assert.Equal(new ZoneObservationCounts(2, 0), Ix.ZoneObservationCountsFor("acme.com"));
        await Resolve(d, "a@acme.com");
        Assert.Single(_src.Calls);
    }

    [Fact]
    public async Task Consumer_domains_are_not_sampled()
    {
        AddMany("gmail.com", 5, -480);
        AddMany("web.de", 5, -480);
        var r = await Resolve(Dir(), "friend@gmail.com", "x@web.de");
        Assert.Empty(_src.Calls);
        Assert.Equal(ZoneSource.None, r[0].Source);
        Assert.Equal("Europe/Berlin", r[1].ZoneId);
        Assert.Equal(ZoneSource.Tld, r[1].Source);
    }

    [Fact]
    public async Task Same_domain_twice_resolves_once()
    {
        AddMany("a.com", 3);
        var r = await Resolve(Dir(), "X@a.com", " y@A.com ");
        Assert.Equal(2, r.Count);
        Assert.Equal("X@a.com", r[0].Email);
        Assert.Equal("y@A.com", r[1].Email);
        Assert.Equal("a.com", r[1].Domain);
        Assert.Single(_src.Calls);
    }

    [Fact]
    public async Task Outlook_gone_and_cancellation_propagate()
    {
        AddMany("a.com", 3);
        _src.Throw = new OutlookUnavailableException();
        await Assert.ThrowsAsync<OutlookUnavailableException>(() => Resolve(Dir(), "x@a.com"));

        _src.Throw = new OperationCanceledException();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Dir().ResolveAsync(["x@a.com"], WorkPriority.Interactive, cts.Token));
    }

    [Fact]
    public async Task Other_source_errors_are_logged_and_swallowed()
    {
        AddMany("acme.de", 3);
        _src.Throw = new InvalidOperationException("secret acme.de");
        var r = await Resolve(Dir(), "x@acme.de");
        Assert.Equal(ZoneSource.Tld, r[0].Source);
        var line = Assert.Single(_log.Lines);
        Assert.Equal("Debug|Meeting times: reading Date headers for time zones failed (InvalidOperationException).", line);
    }

    [Fact]
    public async Task Mismatched_count_writes_nothing()
    {
        AddMany("a.com", 2);
        _src.Override = _ => new int?[] { -480 };
        await Resolve(Dir(), "x@a.com");
        Assert.Equal(0, Count("SELECT COUNT(*) FROM domain_zone_obs"));
        Assert.Contains(_log.Lines, l => l.Contains("failed (InvalidOperationException)"));
    }

    [Fact]
    public async Task Stale_headers_row_is_deleted()
    {
        AddLosAngeles("acme.com");
        var d = Dir();
        await Resolve(d, "x@acme.com");
        Assert.NotNull(Ix.GetDomainZone("acme.com"));
        _src.Offsets.Clear();
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DbFile }.ToString()))
        {
            c.Open();
            c.Execute("DELETE FROM domain_zone_obs");
        }
        var r = await Resolve(d, "x@acme.com");
        Assert.Equal(ZoneSource.None, r[0].Source);
        Assert.Null(Ix.GetDomainZone("acme.com"));
    }

    [Fact]
    public async Task Lookup_after_clearing_user_zone_uses_stored_observations()
    {
        AddLosAngeles("acme.com");
        var d = Dir();
        await Resolve(d, "x@acme.com");
        d.SetUserZone("acme.com", "Asia/Tokyo");
        d.SetUserZone("acme.com", null);
        Assert.Null(Ix.GetDomainZone("acme.com"));
        var l = d.Lookup("acme.com");
        Assert.Equal("America/Los_Angeles", l.ZoneId);
        Assert.Equal(ZoneSource.Headers, l.Source);
        Assert.Equal("", l.Email);
        Assert.Null(Ix.GetDomainZone("acme.com"));
    }

    [Fact]
    public void SetUserZone_without_index_is_false()
    {
        var d = new ZoneDirectory(() => null, null);
        Assert.False(d.SetUserZone("acme.com", "Asia/Tokyo"));
        Assert.Equal(ZoneSource.None, d.Lookup("acme.com").Source);
    }

    [Fact]
    public async Task Logs_contain_no_domains_zones_or_offsets()
    {
        AddLosAngeles("acme.com");
        AddMany("acme.de", 2);
        await Resolve(Dir(), "a@acme.com", "b@acme.de");
        _src.Throw = new InvalidOperationException("acme -480");
        await Resolve(Dir(), "c@acme.de");
        Assert.NotEmpty(_log.Lines);
        foreach (var l in _log.Lines)
        {
            Assert.DoesNotContain("acme", l);
            Assert.DoesNotContain("@", l);
            Assert.DoesNotContain("Europe/", l);
            Assert.DoesNotContain("America/", l);
            Assert.DoesNotContain("-480", l);
        }
    }

    [Fact]
    public void Offer_zone_and_labels()
    {
        var berlin = ZoneDirectory.ToOfferZone("Europe/Berlin")!;
        Assert.Equal("CET", berlin.Label);
        Assert.True(berlin.European);
        var fixedZone = ZoneDirectory.ToOfferZone("UTC+08:00")!;
        Assert.Null(fixedZone.Label);
        Assert.False(fixedZone.European);
        Assert.Null(ZoneDirectory.ToOfferZone("junk"));
        Assert.Equal("UTC+5:30", ZoneDirectory.LabelAt("UTC+05:30", DateTimeOffset.UtcNow));
        Assert.Null(ZoneDirectory.LabelAt("junk", DateTimeOffset.UtcNow));
        Assert.Equal("tld", ZoneDirectory.SourceName(ZoneSource.Tld));
        Assert.Equal("none", ZoneDirectory.SourceName(ZoneSource.None));
    }
}
