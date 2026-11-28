using Dapper;

namespace ClippysRevenge.Core;

/// <param name="EntryId">emails.entry_id of an indexed email (matched case-insensitively, as elsewhere).</param>
/// <param name="Domain">Lower-case sender domain (the caller normalizes).</param>
/// <param name="OffsetMinutes">Null = read, but no usable Date offset.</param>
public sealed record ZoneObservationWrite(string EntryId, string Domain, int? OffsetMinutes);

/// <summary>One domain_zones row. Source: "headers" | "user".</summary>
public sealed record DomainZoneRow(string Domain, string ZoneId, string Source, int Samples, DateTimeOffset Updated);

/// <param name="Checked">All domain_zone_obs rows of the domain.</param>
/// <param name="Usable">Rows with offset_minutes not null and not 0.</param>
public readonly record struct ZoneObservationCounts(int Checked, int Usable);

// domain_zone_obs / domain_zones members (SPEC 9.1 schema 6, 21.10). Offsets, dates and zone ids only: no header text.
public sealed partial class EmailIndex
{
    public const int MaxZoneSampleCandidates = 500;
    public const string ZoneSourceHeaders = "headers";
    public const string ZoneSourceUser = "user";

    private const string RecordZoneObsSql = """
        INSERT INTO domain_zone_obs (email_id, domain, offset_minutes, observed)
        SELECT id, @domain, @off, event_time FROM emails WHERE entry_id = @entry
        ON CONFLICT(email_id) DO UPDATE SET domain = excluded.domain, offset_minutes = excluded.offset_minutes,
          observed = excluded.observed
        """;

    /// <summary>For each write whose EntryId is an indexed email: insert, or on email_id conflict overwrite
    /// domain and offset_minutes; observed = that email's event_time. Writes for unknown entry ids are skipped.
    /// One transaction. Returns the number of rows written.</summary>
    /// <exception cref="ArgumentNullException">writes or an element is null.</exception>
    /// <exception cref="ArgumentException">A Domain or EntryId is null/blank, or a Domain isn't lower-case. Nothing is written.</exception>
    public int RecordZoneObservations(IReadOnlyList<ZoneObservationWrite> writes)
    {
        ArgumentNullException.ThrowIfNull(writes);
        foreach (var w in writes)
        {
            ArgumentNullException.ThrowIfNull(w);
            if (string.IsNullOrWhiteSpace(w.EntryId)) throw new ArgumentException("EntryId is blank.", nameof(writes));
            if (string.IsNullOrWhiteSpace(w.Domain)) throw new ArgumentException("Domain is blank.", nameof(writes));
            if (!string.Equals(w.Domain, w.Domain.ToLowerInvariant(), StringComparison.Ordinal))
                throw new ArgumentException("Domain must be lower-case.", nameof(writes));
        }
        if (writes.Count == 0) return 0;
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        var written = 0;
        foreach (var w in writes)
        {
            var n = conn.Execute(RecordZoneObsSql, new { domain = w.Domain, off = w.OffsetMinutes, entry = w.EntryId }, tx);
            if (n == 0)
            {
                var upper = w.EntryId.ToUpperInvariant();
                if (!string.Equals(upper, w.EntryId, StringComparison.Ordinal))
                    n = conn.Execute(RecordZoneObsSql, new { domain = w.Domain, off = w.OffsetMinutes, entry = upper }, tx);
            }
            if (n > 0) written++;
        }
        tx.Commit();
        return written;
    }

    /// <summary>All observations of the domain (offset may be null), ordered by observed.</summary>
    public IReadOnlyList<ZoneObservation> ZoneObservations(string domain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        using var conn = OpenConnection();
        return conn.Query<ZoneObsRow>(
                "SELECT offset_minutes AS OffsetMinutes, observed AS Observed FROM domain_zone_obs WHERE domain = @domain ORDER BY observed, email_id",
                new { domain })
            .Select(r => new ZoneObservation(r.OffsetMinutes, DateTimeOffset.FromUnixTimeSeconds(r.Observed)))
            .ToList();
    }

    public ZoneObservationCounts ZoneObservationCountsFor(string domain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        using var conn = OpenConnection();
        var r = conn.QuerySingle<ZoneCountRow>(
            "SELECT COUNT(*) AS Checked, COALESCE(SUM(offset_minutes IS NOT NULL AND offset_minutes <> 0), 0) AS Usable " +
            "FROM domain_zone_obs WHERE domain = @domain", new { domain });
        return new ZoneObservationCounts((int)r.Checked, (int)r.Usable);
    }

    /// <summary>Emails whose sender_email ends with "@" + domain (ASCII case-insensitive LIKE) and that have no
    /// domain_zone_obs row, newest event_time first, then id descending, at most min(limit, MaxZoneSampleCandidates).</summary>
    /// <exception cref="ArgumentException">domain null/blank or containing '%', '_', '@' or whitespace.</exception>
    public IReadOnlyList<ZoneSampleRow> ZoneSampleCandidates(string domain, int limit = MaxZoneSampleCandidates)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        if (domain.Any(ch => ch is '%' or '_' or '@' || char.IsWhiteSpace(ch)))
            throw new ArgumentException("Domain contains a character that is not allowed.", nameof(domain));
        if (limit < 1) return [];
        using var conn = OpenConnection();
        return conn.Query<ZoneSampleDbRow>("""
                SELECT e.id AS Id, e.entry_id AS EntryId, e.event_time AS EventTime FROM emails e
                WHERE e.sender_email LIKE '%@' || @domain
                  AND NOT EXISTS (SELECT 1 FROM domain_zone_obs o WHERE o.email_id = e.id)
                ORDER BY e.event_time DESC, e.id DESC LIMIT @limit
                """, new { domain, limit = Math.Min(limit, MaxZoneSampleCandidates) })
            .Select(r => new ZoneSampleRow(r.Id, r.EntryId, DateTimeOffset.FromUnixTimeSeconds(r.EventTime)))
            .ToList();
    }

    public DomainZoneRow? GetDomainZone(string domain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        using var conn = OpenConnection();
        var r = conn.QuerySingleOrDefault<DomainZoneDbRow>(
            "SELECT domain AS Domain, zone_id AS ZoneId, source AS Source, samples AS Samples, updated AS Updated " +
            "FROM domain_zones WHERE domain = @domain", new { domain });
        return r is null ? null
            : new DomainZoneRow(r.Domain, r.ZoneId, r.Source, (int)r.Samples, DateTimeOffset.FromUnixTimeSeconds(r.Updated));
    }

    /// <summary>Insert or replace the domain's row.</summary>
    /// <exception cref="ArgumentException">domain/zoneId blank, source not "headers"/"user", samples &lt; 0.</exception>
    public void SetDomainZone(string domain, string zoneId, string source, int samples, DateTimeOffset updated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        ArgumentException.ThrowIfNullOrWhiteSpace(zoneId);
        if (source != ZoneSourceHeaders && source != ZoneSourceUser)
            throw new ArgumentException("Source must be 'headers' or 'user'.", nameof(source));
        ArgumentOutOfRangeException.ThrowIfNegative(samples);
        using var conn = OpenConnection();
        conn.Execute("""
            INSERT INTO domain_zones (domain, zone_id, source, samples, updated) VALUES (@domain, @zoneId, @source, @samples, @updated)
            ON CONFLICT(domain) DO UPDATE SET zone_id = excluded.zone_id, source = excluded.source,
              samples = excluded.samples, updated = excluded.updated
            """, new { domain, zoneId, source, samples, updated = updated.ToUnixTimeSeconds() });
    }

    /// <summary>Deletes the domain's row only when its source equals the given one. True when a row went.</summary>
    public bool DeleteDomainZone(string domain, string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        using var conn = OpenConnection();
        return conn.Execute("DELETE FROM domain_zones WHERE domain = @domain AND source = @source", new { domain, source }) > 0;
    }

    private sealed class ZoneObsRow
    {
        public int? OffsetMinutes { get; set; }
        public long Observed { get; set; }
    }

    private sealed class ZoneCountRow
    {
        public long Checked { get; set; }
        public long Usable { get; set; }
    }

    private sealed class ZoneSampleDbRow
    {
        public long Id { get; set; }
        public string EntryId { get; set; } = "";
        public long EventTime { get; set; }
    }

    private sealed class DomainZoneDbRow
    {
        public string Domain { get; set; } = "";
        public string ZoneId { get; set; } = "";
        public string Source { get; set; } = "";
        public long Samples { get; set; }
        public long Updated { get; set; }
    }
}
