using ClippysRevenge.Core;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ClippysRevenge.Core.Tests;

public class EmailIndexZonesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "clippy-zones-" + Guid.NewGuid().ToString("N"));
    private string DbFile => Path.Combine(_dir, "index.db");
    private static readonly DateTimeOffset Jan = DateTimeOffset.Parse("2026-01-10T10:00:00Z");
    private static readonly DateTimeOffset Mar = DateTimeOffset.Parse("2026-03-10T10:00:00Z");
    private static readonly DateTimeOffset Jul = DateTimeOffset.Parse("2026-07-10T10:00:00Z");
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-08-01T00:00:00Z");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static IndexedEmail Mail(string id, string sender, DateTimeOffset time) => new()
    {
        EntryId = id,
        Folder = "Inbox",
        Subject = "s",
        SenderEmail = sender,
        EventTime = time,
        Attachments = [],
    };

    private EmailIndex Seeded()
    {
        var ix = new EmailIndex(DbFile);
        ix.UpsertBatch([
            Mail("E1", "a@acme.de", Jan), Mail("E2", "b@acme.de", Mar), Mail("E3", "c@ACME.DE", Jul),
            Mail("O1", "x@other.com", Mar)]);
        return ix;
    }

    private SqliteConnection Raw()
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DbFile, Pooling = true }.ToString());
        c.Open();
        return c;
    }

    private long Count(string sql)
    {
        using var c = Raw();
        return c.ExecuteScalar<long>(sql);
    }

    [Fact]
    public void Fresh_index_has_tables_and_version_6()
    {
        _ = new EmailIndex(DbFile);
        Assert.Equal(2, Count("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('domain_zone_obs','domain_zones')"));
        using var c = Raw();
        Assert.Equal("6", c.ExecuteScalar<string>("SELECT value FROM meta WHERE key='schema_version'"));
    }

    [Fact]
    public void Record_and_read_observations()
    {
        var ix = Seeded();
        var n = ix.RecordZoneObservations([
            new("E1", "acme.de", 60), new("E2", "acme.de", null), new("nope", "acme.de", 60)]);
        Assert.Equal(2, n);
        var obs = ix.ZoneObservations("acme.de");
        Assert.Equal([new ZoneObservation(60, Jan), new ZoneObservation(null, Mar)], obs);
        Assert.Equal(new ZoneObservationCounts(2, 1), ix.ZoneObservationCountsFor("acme.de"));
    }

    [Fact]
    public void Zero_offset_is_checked_but_not_usable()
    {
        var ix = Seeded();
        ix.RecordZoneObservations([new("E1", "acme.de", 0)]);
        Assert.Equal(new ZoneObservationCounts(1, 0), ix.ZoneObservationCountsFor("acme.de"));
        Assert.Equal(new ZoneObservationCounts(0, 0), ix.ZoneObservationCountsFor("none.org"));
    }

    [Fact]
    public void Re_recording_overwrites()
    {
        var ix = Seeded();
        ix.RecordZoneObservations([new("E1", "acme.de", 60), new("E2", "acme.de", null)]);
        ix.RecordZoneObservations([new("E1", "acme.de", 120)]);
        Assert.Equal(2, Count("SELECT COUNT(*) FROM domain_zone_obs"));
        Assert.Equal(120, ix.ZoneObservations("acme.de")[0].OffsetMinutes);
    }

    [Fact]
    public void Entry_id_matches_upper_case_fallback()
    {
        var ix = new EmailIndex(DbFile);
        ix.UpsertBatch([Mail("ABC123", "a@acme.de", Jan)]);
        Assert.Equal(1, ix.RecordZoneObservations([new("abc123", "acme.de", 60)]));
    }

    [Fact]
    public void Candidates_skip_observed_and_other_domains()
    {
        var ix = Seeded();
        ix.RecordZoneObservations([new("E1", "acme.de", 60), new("E2", "acme.de", null)]);
        var rows = ix.ZoneSampleCandidates("acme.de");
        var r = Assert.Single(rows);
        Assert.Equal("E3", r.EntryId);
        Assert.Equal(Jul, r.EventTime);
        Assert.Empty(ix.ZoneSampleCandidates("acme.de", 0));
        Assert.Throws<ArgumentException>(() => ix.ZoneSampleCandidates("a%b.com"));
        Assert.Throws<ArgumentException>(() => ix.ZoneSampleCandidates("a_b.com"));
        Assert.Throws<ArgumentException>(() => ix.ZoneSampleCandidates("@acme.de"));
        Assert.Throws<ArgumentException>(() => ix.ZoneSampleCandidates(" "));
    }

    [Fact]
    public void Candidates_are_newest_first_and_limited()
    {
        var ix = Seeded();
        var rows = ix.ZoneSampleCandidates("acme.de", 2);
        Assert.Equal(["E3", "E2"], rows.Select(r => r.EntryId));
    }

    [Fact]
    public void Deleting_email_cascades_observation()
    {
        var ix = Seeded();
        ix.RecordZoneObservations([new("E1", "acme.de", 60), new("E2", "acme.de", 60)]);
        ix.Delete(["E1"]);
        Assert.Equal(1, Count("SELECT COUNT(*) FROM domain_zone_obs"));
    }

    [Fact]
    public void Domain_zone_round_trips_and_replaces()
    {
        var ix = Seeded();
        Assert.Null(ix.GetDomainZone("acme.de"));
        ix.SetDomainZone("acme.de", "Europe/Berlin", "headers", 3, T0);
        Assert.Equal(new DomainZoneRow("acme.de", "Europe/Berlin", "headers", 3, T0), ix.GetDomainZone("acme.de"));
        ix.SetDomainZone("acme.de", "Europe/Paris", "user", 0, T0);
        Assert.Equal(new DomainZoneRow("acme.de", "Europe/Paris", "user", 0, T0), ix.GetDomainZone("acme.de"));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM domain_zones"));
        Assert.Throws<ArgumentException>(() => ix.SetDomainZone("acme.de", "UTC", "tld", 0, T0));
        Assert.Throws<ArgumentException>(() => ix.SetDomainZone("", "UTC", "user", 0, T0));
        Assert.Throws<ArgumentException>(() => ix.SetDomainZone("acme.de", " ", "user", 0, T0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ix.SetDomainZone("acme.de", "UTC", "user", -1, T0));
    }

    [Fact]
    public void Delete_domain_zone_only_matches_source()
    {
        var ix = Seeded();
        ix.SetDomainZone("acme.de", "Europe/Berlin", "user", 0, T0);
        Assert.False(ix.DeleteDomainZone("acme.de", "headers"));
        Assert.NotNull(ix.GetDomainZone("acme.de"));
        Assert.True(ix.DeleteDomainZone("acme.de", "user"));
        Assert.Null(ix.GetDomainZone("acme.de"));
    }

    [Fact]
    public void Purge_removes_orphaned_headers_rows_only()
    {
        var ix = new EmailIndex(DbFile);
        ix.UpsertBatch([
            Mail("A1", "a@old.de", Jan), Mail("B1", "b@keep.de", Jan), Mail("B2", "b@keep.de", Jul)]);
        ix.RecordZoneObservations([new("A1", "old.de", 60), new("B1", "keep.de", 60), new("B2", "keep.de", 60)]);
        ix.SetDomainZone("old.de", "Europe/Berlin", "headers", 1, T0);
        ix.SetDomainZone("keep.de", "Europe/Berlin", "headers", 2, T0);
        ix.SetDomainZone("user.de", "Europe/Paris", "user", 0, T0);

        Assert.Equal(2, ix.PurgeOlderThan(DateTimeOffset.Parse("2026-02-01T00:00:00Z")));
        Assert.Null(ix.GetDomainZone("old.de"));
        Assert.NotNull(ix.GetDomainZone("keep.de"));
        Assert.NotNull(ix.GetDomainZone("user.de"));
    }

    [Fact]
    public void Upper_case_domain_throws_and_writes_nothing()
    {
        var ix = Seeded();
        Assert.Throws<ArgumentException>(() => ix.RecordZoneObservations([new("E1", "acme.de", 60), new("E2", "ACME.de", 60)]));
        Assert.Equal(0, Count("SELECT COUNT(*) FROM domain_zone_obs"));
        Assert.Throws<ArgumentException>(() => ix.RecordZoneObservations([new("", "acme.de", 60)]));
        Assert.Throws<ArgumentException>(() => ix.RecordZoneObservations([new("E1", " ", 60)]));
        Assert.Throws<ArgumentNullException>(() => ix.RecordZoneObservations(null!));
        Assert.Throws<ArgumentNullException>(() => ix.RecordZoneObservations([null!]));
    }
}
