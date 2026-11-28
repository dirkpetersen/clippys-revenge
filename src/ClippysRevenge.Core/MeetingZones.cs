namespace ClippysRevenge.Core;

/// <param name="ZoneId">Identity for dedupe/counting (ordinal).</param>
/// <param name="Zone">The time zone.</param>
/// <param name="Label">Season-independent label, or null (shown as TimeZoneLabels.OffsetLabel at each option's start).</param>
/// <param name="European">True for European zones (SPEC 21.11 heading choice).</param>
public sealed record OfferZone(string ZoneId, TimeZoneInfo Zone, string? Label, bool European);

/// <param name="Range">The option's wall-clock range in that zone.</param>
/// <param name="Label">Never blank.</param>
public readonly record struct ZonedTime(TimeRange Range, string Label);

/// <param name="ForcedZones">time_zones then CET from offer_cet (SPEC 21.11), in order.</param>
/// <param name="AttendeeZones">One entry per attendee with a zone, attendee order.</param>
/// <param name="SpreadDays">True when any attendee is external (SPEC 21.12): cap = DayCap(count).</param>
/// <param name="CetMissing">Passed through to MeetingOfferSet.CetMissing.</param>
public sealed record MeetingOfferOptions(IReadOnlyList<OfferZone> ForcedZones, IReadOnlyList<OfferZone> AttendeeZones,
    bool SpreadDays, bool CetMissing = false)
{
    public static MeetingOfferOptions None { get; } = new([], [], false);
}

public static class OfferZones
{
    public const int MaxExtraZones = 3;

    /// <summary>SPEC 21.11 "Choice". t0Local: the earliest candidate's start (owner wall clock).</summary>
    public static IReadOnlyList<OfferZone> Choose(IReadOnlyList<OfferZone> forced, IReadOnlyList<OfferZone> attendees,
        TimeZoneInfo ownerZone, DateTime t0Local)
    {
        ArgumentNullException.ThrowIfNull(forced);
        ArgumentNullException.ThrowIfNull(attendees);
        ArgumentNullException.ThrowIfNull(ownerZone);

        var ownerOffset = ownerZone.GetUtcOffset(t0Local);
        var instant = new DateTimeOffset(t0Local, ownerOffset);
        TimeSpan Off(OfferZone z) => z.Zone.GetUtcOffset(instant);

        var ordered = new List<OfferZone>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in forced)
            if (ids.Add(f.ZoneId)) ordered.Add(f);

        var groups = attendees
            .Select((z, i) => (z, i))
            .Where(x => !ids.Contains(x.z.ZoneId))
            .GroupBy(x => x.z.ZoneId, StringComparer.Ordinal)
            .Select(g => (First: g.First(), Count: g.Count()))
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.First.i);
        foreach (var g in groups) ordered.Add(g.First.z);

        var kept = new List<OfferZone>();
        foreach (var z in ordered)
        {
            if (kept.Count >= MaxExtraZones) break;
            var off = Off(z);
            if (off == ownerOffset) continue;
            if (kept.Any(k => Off(k) == off)) continue;
            kept.Add(z);
        }

        return kept.OrderBy(Off).ToList();
    }

    /// <summary>The owner wall-clock range converted to the zone, labelled zone.Label ?? OffsetLabel.</summary>
    public static ZonedTime ToZone(TimeRange ownerRange, TimeZoneInfo ownerZone, OfferZone zone)
    {
        ArgumentNullException.ThrowIfNull(ownerZone);
        ArgumentNullException.ThrowIfNull(zone);

        DateTime Conv(DateTime x) =>
            TimeZoneInfo.ConvertTime(new DateTimeOffset(x, ownerZone.GetUtcOffset(x)), zone.Zone).DateTime;

        var startInstant = new DateTimeOffset(ownerRange.Start, ownerZone.GetUtcOffset(ownerRange.Start));
        var label = zone.Label ?? TimeZoneLabels.OffsetLabel(zone.Zone.GetUtcOffset(startInstant));
        return new ZonedTime(new TimeRange(Conv(ownerRange.Start), Conv(ownerRange.End)), label);
    }
}
