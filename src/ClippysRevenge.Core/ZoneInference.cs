namespace ClippysRevenge.Core;

/// <param name="OffsetMinutes">The Date header offset, or null (none/unknown/unparsable).</param>
/// <param name="ObservedUtc">The email's event_time.</param>
public readonly record struct ZoneObservation(int? OffsetMinutes, DateTimeOffset ObservedUtc);

/// <param name="Samples">Usable observations (offset not null and not 0).</param>
public sealed record InferredZone(string ZoneId, int Samples);

/// <summary>SPEC 21.10 "Inference": the zone of a domain from the Date offsets of its mail. Pure.</summary>
public static class ZoneInference
{
    public const int MinUsable = 3;

    /// <summary>The offset of the first "Date" header in total minutes, or null. Never throws.</summary>
    public static int? DateOffsetMinutes(string? transportHeaders)
    {
        try
        {
            if (string.IsNullOrEmpty(transportHeaders)) return null;
            if (!MailText.Headers(transportHeaders).TryGetValue("Date", out var v)) return null;
            var offset = SenderRegion.DateOffset(v);
            return offset is null ? null : (int)offset.Value.TotalMinutes;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static InferredZone? Infer(IReadOnlyList<ZoneObservation> observations, string? tldZoneId)
    {
        ArgumentNullException.ThrowIfNull(observations);

        var usable = observations.Where(o => o.OffsetMinutes is { } m && m != 0).ToList();
        if (usable.Count < MinUsable) return null;

        var ids = new List<string>(ZoneTable.InferenceOrder);
        if (tldZoneId is not null && !ids.Contains(tldZoneId, StringComparer.Ordinal)) ids.Add(tldZoneId);
        foreach (var m in usable.Select(o => o.OffsetMinutes!.Value).Distinct().Order())
        {
            if (Math.Abs(m) > 14 * 60) continue;
            var id = ZoneTable.FixedId(TimeSpan.FromMinutes(m));
            if (!ids.Contains(id, StringComparer.Ordinal)) ids.Add(id);
        }

        var scored = new List<(string Id, int Score)>();
        foreach (var id in ids)
        {
            var zone = ZoneTable.Resolve(id);
            if (zone is null) continue;
            var score = 0;
            foreach (var o in usable)
                if ((int)zone.GetUtcOffset(o.ObservedUtc).TotalMinutes == o.OffsetMinutes) score++;
            scored.Add((id, score));
        }
        if (scored.Count == 0) return null;

        var best = scored.Max(s => s.Score);
        if (best < MinUsable || best * 5 < usable.Count * 4) return null;

        var tied = scored.Where(s => s.Score == best).Select(s => s.Id).ToList();
        var winner = tldZoneId is not null && tied.Contains(tldZoneId, StringComparer.Ordinal) ? tldZoneId : tied[0];
        return new InferredZone(winner, usable.Count);
    }
}

/// <summary>One index row that may be sampled.</summary>
public sealed record ZoneSampleRow(long EmailId, string EntryId, DateTimeOffset EventTime);

public static class ZoneSampling
{
    /// <summary>SPEC 21.10 "Which emails": newest row of each UTC month (months newest first), then the
    /// second-newest of each, and so on, until k are taken.</summary>
    public static IReadOnlyList<ZoneSampleRow> Pick(IReadOnlyList<ZoneSampleRow> rows, int k)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (k <= 0) return [];

        var months = rows
            .GroupBy(r => (r.EventTime.UtcDateTime.Year, r.EventTime.UtcDateTime.Month))
            .OrderByDescending(g => g.Key.Year).ThenByDescending(g => g.Key.Month)
            .Select(g => g.OrderByDescending(r => r.EventTime).ThenByDescending(r => r.EmailId).ToList())
            .ToList();

        var result = new List<ZoneSampleRow>();
        for (var round = 0; result.Count < k; round++)
        {
            var any = false;
            foreach (var month in months)
            {
                if (round >= month.Count) continue;
                any = true;
                result.Add(month[round]);
                if (result.Count >= k) break;
            }
            if (!any) break;
        }
        return result;
    }
}
