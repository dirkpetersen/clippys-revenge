using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClippysRevenge.Core;

/// <summary>The owner's calendar as read from their free/busy string (SPEC 21.2). Local wall-clock times.</summary>
public sealed class OwnerCalendar
{
    private OwnerCalendar(bool isKnown, IReadOnlyList<TimeRange> busy, IReadOnlyList<TimeRange> tentative,
        int? workStartHour = null, int? workEndHour = null)
    {
        IsKnown = isKnown;
        Busy = busy;
        Tentative = tentative;
        WorkStartHour = workStartHour;
        WorkEndHour = workEndHour;
    }

    /// <summary>Set by WithWorkHours; null on FromFreeBusy results and Unknown.</summary>
    public int? WorkStartHour { get; }

    public int? WorkEndHour { get; }

    /// <summary>A copy with the same IsKnown/Busy/Tentative and the work hours set (SPEC 21.2 day edge).</summary>
    public OwnerCalendar WithWorkHours(int startHour, int endHour)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startHour, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(startHour, 23);
        ArgumentOutOfRangeException.ThrowIfLessThan(endHour, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(endHour, 24);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(endHour, startHour);
        return new OwnerCalendar(IsKnown, Busy, Tentative, startHour, endHour);
    }

    /// <summary>IsKnown = false, no runs. Every tier is None.</summary>
    public static OwnerCalendar Unknown { get; } = new(false, Array.Empty<TimeRange>(), Array.Empty<TimeRange>());

    public bool IsKnown { get; }

    /// <summary>Merged runs of code '2', in time order.</summary>
    public IReadOnlyList<TimeRange> Busy { get; }

    /// <summary>Merged runs of code '1', in time order.</summary>
    public IReadOnlyList<TimeRange> Tentative { get; }

    /// <summary>Slot i covers [start + i*interval, start + (i+1)*interval). '2' is Busy, '1' is Tentative,
    /// '0' '3' '4' '5' are neither. Null or any other character gives Unknown. Empty string is known with no runs.</summary>
    public static OwnerCalendar FromFreeBusy(string? fb, DateTime start, int intervalMinutes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(intervalMinutes, 0);
        if (fb is null) return Unknown;

        var busy = new List<TimeRange>();
        var tentative = new List<TimeRange>();
        int busyStart = -1, tentStart = -1;
        for (var i = 0; i < fb.Length; i++)
        {
            var c = fb[i];
            if (c is not ('0' or '1' or '2' or '3' or '4' or '5')) return Unknown;

            if (c == '2')
            {
                if (busyStart < 0) busyStart = i;
            }
            else if (busyStart >= 0)
            {
                busy.Add(Make(start, busyStart, i, intervalMinutes));
                busyStart = -1;
            }

            if (c == '1')
            {
                if (tentStart < 0) tentStart = i;
            }
            else if (tentStart >= 0)
            {
                tentative.Add(Make(start, tentStart, i, intervalMinutes));
                tentStart = -1;
            }
        }

        if (busyStart >= 0) busy.Add(Make(start, busyStart, fb.Length, intervalMinutes));
        if (tentStart >= 0) tentative.Add(Make(start, tentStart, fb.Length, intervalMinutes));
        return new OwnerCalendar(true, busy, tentative);
    }

    private static TimeRange Make(DateTime start, int from, int to, int interval) =>
        new(start.AddMinutes((double)from * interval), start.AddMinutes((double)to * interval));
}

public enum MeetingTier { Busy = 0, DayEdge = 1, Tentative = 2, None = 3 }

public readonly record struct RankedRange(TimeRange Range, MeetingTier Tier);

public static class MeetingRanking
{
    public const int AdjacencyToleranceMinutes = 15;

    /// <summary>"busy" | "day_edge" | "tentative" | "none" (the JSON value of `adjacent`, SPEC 11.8).</summary>
    public static string Name(MeetingTier tier) => tier switch
    {
        MeetingTier.Busy => "busy",
        MeetingTier.DayEdge => "day_edge",
        MeetingTier.Tentative => "tentative",
        _ => "none",
    };

    /// <summary>Busy, DayEdge → 0; Tentative → 1; None → 2 (SPEC 21.2 rank groups).</summary>
    public static int Group(MeetingTier tier) => tier switch
    {
        MeetingTier.Busy or MeetingTier.DayEdge => 0,
        MeetingTier.Tentative => 1,
        _ => 2,
    };

    /// <summary>SPEC 21.2 day edge: owner known, work hours set, starts at the work start or ends at the work end.</summary>
    public static bool IsDayEdge(TimeRange r, OwnerCalendar owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (!owner.IsKnown || owner.WorkStartHour is not { } s || owner.WorkEndHour is not { } e) return false;
        return r.Start == r.Start.Date.AddHours(s) || r.End == r.End.AddTicks(-1).Date.AddHours(e);
    }

    /// <summary>SPEC 21.2 adjacency. Overlap is never adjacent.</summary>
    public static bool IsAdjacent(TimeRange r, TimeRange ownerInterval)
    {
        var tol = TimeSpan.FromMinutes(AdjacencyToleranceMinutes);
        var after = r.Start - ownerInterval.End;
        if (after >= TimeSpan.Zero && after <= tol && r.Start.Date == LastDay(ownerInterval)) return true;
        var before = ownerInterval.Start - r.End;
        return before >= TimeSpan.Zero && before <= tol && ownerInterval.Start.Date == LastDay(r);
    }

    private static DateTime LastDay(TimeRange x) => x.End.AddTicks(-1).Date;

    /// <summary>Busy when adjacent to any Busy run, else Tentative when adjacent to any Tentative run, else None.</summary>
    public static MeetingTier TierOf(TimeRange r, OwnerCalendar owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (!owner.IsKnown) return MeetingTier.None;
        foreach (var b in owner.Busy)
            if (IsAdjacent(r, b)) return MeetingTier.Busy;
        if (IsDayEdge(r, owner)) return MeetingTier.DayEdge;
        foreach (var t in owner.Tentative)
            if (IsAdjacent(r, t)) return MeetingTier.Tentative;
        return MeetingTier.None;
    }

    /// <summary>Each range with its tier, ordered by tier, then Start (stable).</summary>
    public static IReadOnlyList<RankedRange> Rank(IEnumerable<TimeRange> ranges, OwnerCalendar owner)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        ArgumentNullException.ThrowIfNull(owner);
        return ranges
            .Select(r => new RankedRange(r, TierOf(r, owner)))
            .OrderBy(x => Group(x.Tier))
            .ThenBy(x => x.Range.Start)
            .ToList();
    }
}

public enum MeetingOfferList { Main, OutsideHours }

/// <param name="N">1-based number, continued across the two lists.</param>
/// <param name="Range">Local wall-clock range (the owner's zone).</param>
/// <param name="Tier">Adjacency tier of the range.</param>
/// <param name="List">Which list the option is in.</param>
/// <param name="Cet">The range in CET, or null when the CET part is not shown.</param>
/// <param name="Line">FormatLine output.</param>
public sealed record MeetingOffer(int N, TimeRange Range, MeetingTier Tier, MeetingOfferList List, TimeRange? Cet, string Line)
{
    /// <summary>"main" | "outside_hours" (SPEC 11.8 `list`).</summary>
    public string ListName => List == MeetingOfferList.Main ? "main" : "outside_hours";

    /// <summary>The option in each shown zone, in shown order (SPEC 21.11). Empty without shown zones.</summary>
    public IReadOnlyList<ZonedTime> Zones { get; init; } = [];
}

public sealed record MeetingOfferSet(IReadOnlyList<MeetingOffer> Main, IReadOnlyList<MeetingOffer> OutsideHours,
    bool CetShown, bool CetMissing)
{
    public static MeetingOfferSet Empty { get; } =
        new(Array.Empty<MeetingOffer>(), Array.Empty<MeetingOffer>(), false, false);

    public int Count => Main.Count + OutsideHours.Count;

    /// <summary>Main then OutsideHours (numbering order).</summary>
    public IReadOnlyList<MeetingOffer> All => Main.Concat(OutsideHours).ToList();

    /// <summary>The shown zones, west to east (SPEC 21.11). Empty when none.</summary>
    public IReadOnlyList<OfferZone> ShownZones { get; init; } = [];

    /// <summary>True when ShownZones is empty or every shown zone is European.</summary>
    public bool OutsideHoursIsEuropean => ShownZones.All(z => z.European);

    public string OutsideHeading(string? europeanHeading, string? otherHeading) =>
        OutsideHoursIsEuropean
            ? MeetingOffers.Heading(europeanHeading, MeetingOffers.OutsideHoursHeading)
            : MeetingOffers.Heading(otherHeading, MeetingOffers.OtherZonesHeading);

    /// <summary>SPEC 21.5 text form. "" when Count == 0.</summary>
    public string ToText(string? europeanHeading = null, string? otherHeading = null)
    {
        if (Count == 0) return "";
        var sb = new StringBuilder();
        sb.Append(string.Join("\n", Main.Select(o => o.Line)));
        if (OutsideHours.Count > 0)
        {
            if (Main.Count > 0) sb.Append("\n\n");
            sb.Append(OutsideHeading(europeanHeading, otherHeading)).Append('\n');
            sb.Append(string.Join("\n", OutsideHours.Select(o => o.Line)));
        }

        return sb.ToString();
    }
}

public static class MeetingOffers
{
    public const int CandidateStepMinutes = 30;
    public const int EuropeStartHour = 8;
    public const int EuropeEndHour = 18;
    public const int MaxHeadingLength = 80;
    public const string OutsideHoursHeading = "Outside European office hours:";
    public const string OtherZonesHeading = "Outside office hours in some time zones:";
    public const string CetLabel = "CET";

    /// <summary>SPEC 21.3 candidates, ordered by Start, duplicates removed.</summary>
    public static IReadOnlyList<TimeRange> Candidates(IReadOnlyList<TimeRange> freeBlocks, int durationMinutes)
    {
        ArgumentNullException.ThrowIfNull(freeBlocks);
        ArgumentOutOfRangeException.ThrowIfLessThan(durationMinutes, 1);

        var dur = TimeSpan.FromMinutes(durationMinutes);
        var step = TimeSpan.FromMinutes(CandidateStepMinutes);
        var set = new HashSet<TimeRange>();
        foreach (var b in freeBlocks)
        {
            if (b.Duration < dur) continue;
            for (var s = b.Start; s + dur <= b.End; s += step) set.Add(new TimeRange(s, s + dur));
            set.Add(new TimeRange(b.End - dur, b.End));
        }

        return set.OrderBy(r => r.Start).ThenBy(r => r.End).ToList();
    }

    /// <summary>SPEC 21.3 selection: rank (tier, start), take each candidate that overlaps neither an already
    /// taken one nor any range in alreadyTaken, until count are taken.</summary>
    public static IReadOnlyList<RankedRange> Select(IReadOnlyList<TimeRange> candidates, OwnerCalendar owner, int count,
        IReadOnlyList<TimeRange>? alreadyTaken = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        var taken = new List<RankedRange>();
        foreach (var c in MeetingRanking.Rank(candidates, owner))
        {
            if (taken.Count >= count) break;
            if (taken.Any(t => Overlaps(t.Range, c.Range))) continue;
            if (alreadyTaken is not null && alreadyTaken.Any(t => Overlaps(t, c.Range))) continue;
            taken.Add(c);
        }

        return taken;
    }

    private static bool Overlaps(TimeRange a, TimeRange b) => a.Start < b.End && b.Start < a.End;

    /// <summary>SPEC 21.12 day cap: (count + 1) / 2.</summary>
    public static int DayCap(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return (count + 1) / 2;
    }

    /// <summary>SPEC 21.12: passes 1-4; dayCap null skips passes 1 and 3.</summary>
    public static (IReadOnlyList<RankedRange> Main, IReadOnlyList<RankedRange> Second) SelectLists(
        IReadOnlyList<TimeRange> inHours, IReadOnlyList<TimeRange> outHours, OwnerCalendar owner, int count, int? dayCap)
    {
        ArgumentNullException.ThrowIfNull(inHours);
        ArgumentNullException.ThrowIfNull(outHours);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        if (dayCap is { } dc) ArgumentOutOfRangeException.ThrowIfLessThan(dc, 1);

        var rIn = MeetingRanking.Rank(inHours, owner);
        var rOut = MeetingRanking.Rank(outHours, owner);
        var taken = new List<(RankedRange R, bool InMain)>();
        var perDay = new Dictionary<DateTime, int>();

        void Pass(IReadOnlyList<RankedRange> ranked, bool inMain, bool capped)
        {
            foreach (var c in ranked)
            {
                if (taken.Count >= count) break;
                if (taken.Any(t => Overlaps(t.R.Range, c.Range))) continue;
                var day = c.Range.Start.Date;
                perDay.TryGetValue(day, out var used);
                if (capped && used >= dayCap!.Value) continue;
                taken.Add((c, inMain));
                perDay[day] = used + 1;
            }
        }

        if (dayCap is not null) Pass(rIn, true, true);
        Pass(rIn, true, false);
        if (dayCap is not null) Pass(rOut, false, true);
        Pass(rOut, false, false);

        IReadOnlyList<RankedRange> Pick(bool inMain) => taken.Where(t => t.InMain == inMain).Select(t => t.R)
            .OrderBy(x => MeetingRanking.Group(x.Tier)).ThenBy(x => x.Range.Start).ToList();
        return (Pick(true), Pick(false));
    }

    /// <summary>Pre-M21 pipeline: CET only, no day cap.</summary>
    public static MeetingOfferSet Build(IReadOnlyList<TimeRange> freeBlocks, OwnerCalendar owner, int durationMinutes,
        int count, TimeZoneInfo localZone, string? labelOverride, bool europe, TimeZoneInfo? centralEurope)
    {
        IReadOnlyList<OfferZone> forced = europe && centralEurope is not null
            ? [new OfferZone("Europe/Berlin", centralEurope, CetLabel, true)]
            : [];
        return Build(freeBlocks, owner, durationMinutes, count, localZone, labelOverride,
            new MeetingOfferOptions(forced, [], false, europe && centralEurope is null));
    }

    /// <summary>The M21 pipeline (SPEC 21.3, 21.11, 21.12).</summary>
    public static MeetingOfferSet Build(IReadOnlyList<TimeRange> freeBlocks, OwnerCalendar owner, int durationMinutes,
        int count, TimeZoneInfo localZone, string? labelOverride, MeetingOfferOptions options)
    {
        ArgumentNullException.ThrowIfNull(freeBlocks);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(localZone);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(durationMinutes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        var cands = Candidates(freeBlocks, durationMinutes);
        if (cands.Count == 0)
            return new MeetingOfferSet(Array.Empty<MeetingOffer>(), Array.Empty<MeetingOffer>(), false, options.CetMissing);

        var shown = OfferZones.Choose(options.ForcedZones, options.AttendeeZones, localZone, cands[0].Start);
        IReadOnlyList<TimeRange> inHours = cands;
        IReadOnlyList<TimeRange> outHours = Array.Empty<TimeRange>();
        if (shown.Count > 0)
        {
            var i = new List<TimeRange>();
            var o = new List<TimeRange>();
            foreach (var c in cands)
            {
                var ok = true;
                foreach (var z in shown)
                {
                    var zt = OfferZones.ToZone(c, localZone, z).Range;
                    if (zt.Start < zt.Start.Date.AddHours(EuropeStartHour) || zt.End > zt.Start.Date.AddHours(EuropeEndHour))
                    {
                        ok = false;
                        break;
                    }
                }

                (ok ? i : o).Add(c);
            }

            inHours = i;
            outHours = o;
        }

        var (main, second) = SelectLists(inHours, outHours, owner, count, options.SpreadDays ? DayCap(count) : null);

        var mainOffers = new List<MeetingOffer>();
        var secondOffers = new List<MeetingOffer>();
        var n = 0;
        foreach (var (list, source, target) in new[]
                 {
                     (MeetingOfferList.Main, main, mainOffers),
                     (MeetingOfferList.OutsideHours, second, secondOffers),
                 })
        {
            foreach (var rr in source)
            {
                n++;
                var label = TimeZoneLabels.Resolve(labelOverride, localZone, rr.Range.Start);
                var zones = shown.Select(z => OfferZones.ToZone(rr.Range, localZone, z)).ToList();
                TimeRange? cet = zones.FirstOrDefault(z => z.Label == CetLabel) is { Label: not null } hit ? hit.Range : null;
                target.Add(new MeetingOffer(n, rr.Range, rr.Tier, list, cet, FormatLine(n, rr.Range, label, zones))
                {
                    Zones = zones,
                });
            }
        }

        return new MeetingOfferSet(mainOffers, secondOffers, shown.Any(z => z.Label == CetLabel), options.CetMissing)
        {
            ShownZones = shown,
        };
    }

    /// <summary>SPEC 21.5 M21 line.</summary>
    public static string FormatLine(int n, TimeRange range, string? localLabel, IReadOnlyList<ZonedTime> zones)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(n, 1);
        ArgumentNullException.ThrowIfNull(zones);
        if (range.End <= range.Start) throw new ArgumentException("Range end must be after its start.", nameof(range));
        foreach (var z in zones)
        {
            if (z.Range.End <= z.Range.Start) throw new ArgumentException("Zone range end must be after its start.", nameof(zones));
            if (string.IsNullOrWhiteSpace(z.Label)) throw new ArgumentException("Zone label must not be blank.", nameof(zones));
        }

        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append(ci, $"{n}. {range.Start:ddd} {range.Start:M/d}  {range.Start:HH:mm}–{range.End:HH:mm}");
        if (!string.IsNullOrWhiteSpace(localLabel)) sb.Append(' ').Append(localLabel.Trim());
        if (zones.Count > 0)
        {
            sb.Append("  (");
            for (var i = 0; i < zones.Count; i++)
            {
                var z = zones[i];
                if (i > 0) sb.Append(", ");
                if (z.Range.Start.Date != range.Start.Date) sb.Append(ci, $"{z.Range.Start:ddd} ");
                sb.Append(ci, $"{z.Range.Start:HH:mm}–{z.Range.End:HH:mm} {z.Label.Trim()}");
            }

            sb.Append(')');
        }

        return sb.ToString();
    }

    /// <summary>Pre-M21 line: zones = cet is { } c ? [new ZonedTime(c, CetLabel)] : [].</summary>
    public static string FormatLine(int n, TimeRange range, string? localLabel, TimeRange? cet) =>
        FormatLine(n, range, localLabel, cet is { } c ? new[] { new ZonedTime(c, CetLabel) } : Array.Empty<ZonedTime>());

    /// <summary>Pre-M21: Heading(modelHeading, OutsideHoursHeading).</summary>
    public static string Heading(string? modelHeading) => Heading(modelHeading, OutsideHoursHeading);

    /// <summary>SPEC 21.4 heading rule: the cleaned model heading, or fallback when it's null/invalid.</summary>
    public static string Heading(string? modelHeading, string fallback)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fallback);
        if (modelHeading is null) return fallback;

        var sb = new StringBuilder(modelHeading.Length);
        for (var pos = 0; pos < modelHeading.Length;)
        {
            var status = Rune.DecodeFromUtf16(modelHeading.AsSpan(pos), out var rune, out var used);
            pos += Math.Max(used, 1);
            if (status != System.Buffers.OperationStatus.Done) continue;   // lone surrogate: dropped
            var cat = Rune.GetUnicodeCategory(rune);
            if (cat is UnicodeCategory.Control or UnicodeCategory.Format) continue;
            sb.Append(rune.ToString());
        }

        var collapsed = new StringBuilder(sb.Length);
        var inSpace = false;
        for (var i = 0; i < sb.Length; i++)
        {
            if (char.IsWhiteSpace(sb[i]))
            {
                if (!inSpace) collapsed.Append(' ');
                inSpace = true;
            }
            else
            {
                collapsed.Append(sb[i]);
                inSpace = false;
            }
        }

        var cleaned = collapsed.ToString().Replace("<", "").Replace(">", "").Replace("[", "").Replace("]", "").Trim();
        if (cleaned.Length < 1 || cleaned.Length > MaxHeadingLength || !cleaned.Any(char.IsLetter))
            return fallback;
        return cleaned.EndsWith(':') ? cleaned : cleaned + ":";
    }
}

public static partial class MeetingTimesHtml
{
    public const string CalendarUnreadable = "[[add meeting times: Clippy couldn't read your calendar]]";

    [GeneratedRegex(
        @"(?:<span style=""background-color:#ffff00"">\[\[ *meeting[ _-]times *\]\]</span>)|(?:\[\[ *meeting[ _-]times *\]\])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(@"<(/?)([a-zA-Z][a-zA-Z0-9]*)[^>]*>", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex TagRegex();

    /// <summary>"[[add meeting times: no free time found between yyyy-MM-dd and yyyy-MM-dd]]" (invariant).</summary>
    public static string NoFreeTime(DateOnly first, DateOnly last) =>
        string.Create(CultureInfo.InvariantCulture,
            $"[[add meeting times: no free time found between {first:yyyy-MM-dd} and {last:yyyy-MM-dd}]]");

    /// <summary>True when html contains a placeholder (bare or highlighted).</summary>
    public static bool HasPlaceholder(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        try
        {
            return PlaceholderRegex().IsMatch(html);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>SPEC 21.6 insertion of the offer lines into sanitized HTML.</summary>
    public static string Insert(string sanitizedHtml, MeetingOfferSet offers, string? outsideHoursHeading = null,
        string? otherHeading = null)
    {
        ArgumentNullException.ThrowIfNull(sanitizedHtml);
        ArgumentNullException.ThrowIfNull(offers);
        if (offers.Count == 0) throw new ArgumentException("No offers to insert; use InsertPlaceholder.", nameof(offers));

        var block = new StringBuilder();
        block.Append(string.Join("<br>", offers.Main.Select(o => Esc(o.Line))));
        if (offers.OutsideHours.Count > 0)
        {
            if (offers.Main.Count > 0) block.Append("<br><br>");
            block.Append(Esc(offers.OutsideHeading(outsideHoursHeading, otherHeading))).Append("<br>");
            block.Append(string.Join("<br>", offers.OutsideHours.Select(o => Esc(o.Line))));
        }

        return Place(sanitizedHtml, block.ToString());
    }

    /// <summary>"Nothing to offer": puts placeholderText, highlighted, where the offers would have gone.</summary>
    public static string InsertPlaceholder(string sanitizedHtml, string placeholderText)
    {
        ArgumentNullException.ThrowIfNull(sanitizedHtml);
        ArgumentNullException.ThrowIfNull(placeholderText);
        return Place(sanitizedHtml, DraftHtml.HighlightOpen + Esc(placeholderText) + DraftHtml.HighlightClose);
    }

    private static string Esc(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("  ", "&nbsp; ");

    private static readonly string[] BeforeNoBreak = ["<p>", "<li>", "<blockquote>", "<br>"];
    private static readonly string[] AfterNoBreak = ["</p>", "</li>", "</blockquote>", "<br>"];

    private static string Place(string html, string block)
    {
        Match m;
        try
        {
            m = PlaceholderRegex().Match(html);
        }
        catch (RegexMatchTimeoutException)
        {
            m = Match.Empty;
        }

        if (m.Success)
        {
            var before = html[..m.Index];
            var after = html[(m.Index + m.Length)..];
            var bt = before.TrimEnd();
            var prefix = bt.Length == 0 || BeforeNoBreak.Any(t => bt.EndsWith(t, StringComparison.OrdinalIgnoreCase))
                ? "" : "<br>";
            var at = after.TrimStart();
            var suffix = at.Length == 0 || AfterNoBreak.Any(t => at.StartsWith(t, StringComparison.OrdinalIgnoreCase))
                ? "" : "<br>";
            return before + prefix + block + suffix + after;
        }

        var depth = 0;
        var pStarts = new List<int>();
        try
        {
            foreach (Match t in TagRegex().Matches(html))
            {
                var isEnd = t.Groups[1].Length > 0;
                var name = t.Groups[2].Value;
                if (name.Equals("br", StringComparison.OrdinalIgnoreCase) || t.Value.EndsWith("/>", StringComparison.Ordinal))
                    continue;
                if (isEnd)
                {
                    if (depth > 0) depth--;
                }
                else
                {
                    if (depth == 0 && name.Equals("p", StringComparison.OrdinalIgnoreCase)) pStarts.Add(t.Index);
                    depth++;
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            pStarts.Clear();
        }

        var wrapped = "<p>" + block + "</p>";
        return pStarts.Count >= 2 ? html.Insert(pStarts[^1], wrapped) : html + wrapped;
    }
}
