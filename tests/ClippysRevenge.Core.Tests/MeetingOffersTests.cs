using System.Globalization;

namespace ClippysRevenge.Core.Tests;

public class MeetingOffersTests
{
    private static readonly TimeZoneInfo PT = TestZones.Pacific();
    private static readonly TimeZoneInfo UTC = TestZones.Utc();
    private static readonly TimeZoneInfo BER = TestZones.Berlin();

    private static DateTime D(int day, int h, int m = 0) => new(2025, 11, day, h, m, 0);
    private static TimeRange R(DateTime a, DateTime b) => new(a, b);
    private static TimeRange Blk(int day, int h1, int h2) => R(D(day, h1), D(day, h2));

    private static OwnerCalendar Owner(IEnumerable<TimeRange> busy, IEnumerable<TimeRange> tentative)
    {
        var origin = new DateTime(2025, 11, 17);
        var chars = new char[7 * 96];
        Array.Fill(chars, '0');
        void Mark(IEnumerable<TimeRange> rs, char c)
        {
            foreach (var r in rs)
            {
                var from = (int)((r.Start - origin).TotalMinutes / 15);
                var to = (int)((r.End - origin).TotalMinutes / 15);
                for (var i = from; i < to; i++) chars[i] = c;
            }
        }
        Mark(tentative, '1');
        Mark(busy, '2');
        return OwnerCalendar.FromFreeBusy(new string(chars), origin, 15);
    }

    private static MeetingOfferSet Build(IReadOnlyList<TimeRange> blocks, int count, TimeZoneInfo local,
        bool europe = false, TimeZoneInfo? cet = null, OwnerCalendar? owner = null, int dur = 60) =>
        MeetingOffers.Build(blocks, owner ?? OwnerCalendar.Unknown, dur, count, local, null, europe, cet);

    // ---------------------------------------------------------------- T3

    [Fact]
    public void CandidatesStepAndEndAligned()
    {
        var c = MeetingOffers.Candidates([R(D(18, 9), D(18, 11, 15))], 60);
        Assert.Equal(
            [R(D(18, 9), D(18, 10)), R(D(18, 9, 30), D(18, 10, 30)), R(D(18, 10), D(18, 11)), R(D(18, 10, 15), D(18, 11, 15))],
            c.ToArray());
    }

    [Fact]
    public void CandidatesEdgeCases()
    {
        Assert.Single(MeetingOffers.Candidates([Blk(18, 9, 10)], 60));
        Assert.Empty(MeetingOffers.Candidates([R(D(18, 9), D(18, 9, 45))], 60));
        Assert.Throws<ArgumentOutOfRangeException>(() => MeetingOffers.Candidates([Blk(18, 9, 10)], 0));
    }

    [Fact]
    public void SelectionOrderByTier()
    {
        var owner = Owner([Blk(21, 10, 11)], [R(D(19, 10), D(19, 10, 30))]);
        var set = Build([Blk(18, 13, 14), Blk(19, 9, 10), Blk(21, 11, 12)], 3, PT, owner: owner);
        Assert.Equal(
            ["1. Fri 11/21  11:00–12:00 PT", "2. Wed 11/19  09:00–10:00 PT", "3. Tue 11/18  13:00–14:00 PT"],
            set.Main.Select(o => o.Line).ToArray());
        Assert.Equal([MeetingTier.Busy, MeetingTier.Tentative, MeetingTier.None], set.Main.Select(o => o.Tier).ToArray());
    }

    [Fact]
    public void NoOverlaps()
    {
        var set = Build([Blk(18, 9, 12)], 5, PT);
        Assert.Equal(3, set.Count);
        Assert.Equal([D(18, 9), D(18, 10), D(18, 11)], set.Main.Select(o => o.Range.Start).ToArray());
    }

    [Fact]
    public void CountLimits()
    {
        Assert.Equal(2, Build([Blk(18, 9, 17)], 2, PT).Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => Build([Blk(18, 9, 17)], 0, PT));
    }

    [Fact]
    public void SelectHonoursAlreadyTaken()
    {
        var sel = MeetingOffers.Select([Blk(18, 9, 10), Blk(18, 10, 11)], OwnerCalendar.Unknown, 2,
            [R(D(18, 9, 30), D(18, 10, 30))]);
        Assert.Empty(sel);
    }

    [Fact]
    public void NoCandidatesIsEmpty()
    {
        var set = Build([R(D(18, 9), D(18, 9, 30))], 3, PT);
        Assert.Equal(0, set.Count);
        Assert.Equal("", set.ToText());
        Assert.False(set.CetShown);
        Assert.False(set.CetMissing);
        Assert.Empty(MeetingOfferSet.Empty.All);
    }

    // ---------------------------------------------------------------- T4

    [Fact]
    public void EuropeAllInHours()
    {
        var set = Build([Blk(18, 8, 9), Blk(19, 8, 9)], 2, PT, true, BER);
        Assert.Equal(
            "1. Tue 11/18  08:00–09:00 PT  (17:00–18:00 CET)\n2. Wed 11/19  08:00–09:00 PT  (17:00–18:00 CET)",
            set.ToText());
        Assert.Empty(set.OutsideHours);
        Assert.True(set.CetShown);
    }

    [Fact]
    public void EuropeMixed()
    {
        var set = Build([Blk(18, 8, 10), Blk(19, 13, 14)], 3, PT, true, BER);
        Assert.Equal(
            "1. Tue 11/18  08:00–09:00 PT  (17:00–18:00 CET)\n\nOutside European office hours:\n"
            + "2. Tue 11/18  09:00–10:00 PT  (18:00–19:00 CET)\n3. Wed 11/19  13:00–14:00 PT  (22:00–23:00 CET)",
            set.ToText());
        Assert.Equal([MeetingOfferList.Main, MeetingOfferList.OutsideHours, MeetingOfferList.OutsideHours],
            set.All.Select(o => o.List).ToArray());
        Assert.Equal(["main", "outside_hours", "outside_hours"], set.All.Select(o => o.ListName).ToArray());
        Assert.Equal([1, 2, 3], set.All.Select(o => o.N).ToArray());
    }

    [Fact]
    public void EuropeNoneInHours()
    {
        var set = Build([Blk(19, 13, 15)], 2, PT, true, BER);
        Assert.Equal(
            "Outside European office hours:\n1. Wed 11/19  13:00–14:00 PT  (22:00–23:00 CET)\n2. Wed 11/19  14:00–15:00 PT  (23:00–00:00 CET)",
            set.ToText());
        Assert.Empty(set.Main);
    }

    [Theory]
    [InlineData(7, 0, 8, 0, true)]
    [InlineData(16, 0, 17, 0, true)]
    [InlineData(16, 30, 17, 30, false)]
    [InlineData(6, 30, 7, 30, false)]
    public void EuropeBoundaries(int h1, int m1, int h2, int m2, bool inHours)
    {
        var set = Build([R(D(18, h1, m1), D(18, h2, m2))], 1, UTC, true, BER);
        var o = Assert.Single(set.All);
        Assert.Equal(inHours ? MeetingOfferList.Main : MeetingOfferList.OutsideHours, o.List);
    }

    [Fact]
    public void EuropeSummer()
    {
        var set = Build([R(new DateTime(2025, 7, 15, 6, 0, 0), new DateTime(2025, 7, 15, 7, 0, 0))], 1, UTC, true, BER);
        var o = Assert.Single(set.Main);
        Assert.Equal("1. Tue 7/15  06:00–07:00 UTC  (08:00–09:00 CET)", o.Line);
    }

    [Fact]
    public void OwnerAlreadyInCet()
    {
        var set = Build([Blk(18, 19, 20)], 1, BER, true, BER);
        Assert.False(set.CetShown);
        Assert.DoesNotContain("(", set.Main[0].Line);
        Assert.Empty(set.OutsideHours);
        Assert.DoesNotContain("Outside", set.ToText());
    }

    [Fact]
    public void CetZoneMissing()
    {
        var set = Build([Blk(18, 8, 10), Blk(19, 13, 14)], 3, PT, true, null);
        Assert.True(set.CetMissing);
        Assert.False(set.CetShown);
        Assert.Equal([D(18, 8), D(18, 9), D(19, 13)], set.Main.Select(o => o.Range.Start).ToArray());
        Assert.All(set.All, o => Assert.Null(o.Cet));
        Assert.Empty(set.OutsideHours);
    }

    [Fact]
    public void EuropeFalseHasNoCet()
    {
        var set = Build([Blk(19, 13, 15)], 2, PT, false, BER);
        Assert.False(set.CetMissing);
        Assert.False(set.CetShown);
        Assert.All(set.All, o => Assert.DoesNotContain("CET", o.Line));
        Assert.Empty(set.OutsideHours);
    }

    [Fact]
    public void ModelHeadingInText()
    {
        var set = Build([Blk(18, 8, 10), Blk(19, 13, 14)], 3, PT, true, BER);
        Assert.Contains("\nAußerhalb der Bürozeiten in Europa:\n", set.ToText("Außerhalb der Bürozeiten in Europa"));
    }

    // ---------------------------------------------------------------- T5

    [Fact]
    public void ExampleLines()
    {
        var owner = Owner([Blk(18, 9, 10), Blk(19, 13, 14)], []);
        var set = Build([Blk(18, 10, 11), Blk(19, 14, 15)], 2, PT, true, BER, owner);
        Assert.Empty(set.Main);
        Assert.Equal("1. Tue 11/18  10:00–11:00 PT  (19:00–20:00 CET)", set.OutsideHours[0].Line);
        Assert.Equal("2. Wed 11/19  14:00–15:00 PT  (23:00–00:00 CET)", set.OutsideHours[1].Line);
        Assert.All(set.OutsideHours, o => Assert.Equal(MeetingTier.Busy, o.Tier));
        Assert.Equal("1. Tue 11/18  10:00–11:00 PT  (19:00–20:00 CET)",
            MeetingOffers.FormatLine(1, Blk(18, 10, 11), "PT", Blk(18, 19, 20)));
        Assert.Equal("2. Wed 11/19  14:00–15:00 PT  (23:00–00:00 CET)",
            MeetingOffers.FormatLine(2, Blk(19, 14, 15), "PT", R(D(19, 23), D(20, 0))));
    }

    [Fact]
    public void FormatLineMidnightEnd() =>
        Assert.Equal("1. Mon 11/17  23:00–00:00 PT", MeetingOffers.FormatLine(1, R(D(17, 23), D(18, 0)), "PT", (TimeRange?)null));

    [Fact]
    public void FormatLineBlankLabel()
    {
        Assert.Equal("3. Tue 11/18  10:00–11:00", MeetingOffers.FormatLine(3, Blk(18, 10, 11), "  ", (TimeRange?)null));
        Assert.Equal("3. Tue 11/18  10:00–11:00", MeetingOffers.FormatLine(3, Blk(18, 10, 11), null, (TimeRange?)null));
    }

    [Fact]
    public void FormatLineUsesEnDashAndInvariantCulture()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var line = MeetingOffers.FormatLine(1, Blk(18, 10, 11), "PT", Blk(18, 19, 20));
            Assert.Equal("1. Tue 11/18  10:00–11:00 PT  (19:00–20:00 CET)", line);
            Assert.Contains('–', line);
            Assert.DoesNotContain("10:00-11:00", line);
        }
        finally
        {
            CultureInfo.CurrentCulture = old;
        }
    }

    [Fact]
    public void FormatLineValidation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MeetingOffers.FormatLine(0, Blk(18, 10, 11), "PT", (TimeRange?)null));
        Assert.Throws<ArgumentException>(() => MeetingOffers.FormatLine(1, R(D(18, 11), D(18, 10)), "PT", (TimeRange?)null));
        Assert.Throws<ArgumentException>(() => MeetingOffers.FormatLine(1, Blk(18, 10, 11), "PT", R(D(18, 20), D(18, 19))));
    }

    // ---------------------------------------------------------------- T6

    [Theory]
    [InlineData(null, "Outside European office hours:")]
    [InlineData("", "Outside European office hours:")]
    [InlineData("   ", "Outside European office hours:")]
    [InlineData("Außerhalb der Bürozeiten", "Außerhalb der Bürozeiten:")]
    [InlineData("Hors des heures de bureau européennes :", "Hors des heures de bureau européennes :")]
    [InlineData("a\u0007b", "ab:")]
    [InlineData("a\u202Eb\u200Bc", "abc:")]
    [InlineData("\u202E\u200B", "Outside European office hours:")]
    [InlineData("x \t\n  y", "x y:")]
    [InlineData("[[x]] <b>", "x b:")]
    [InlineData("12345", "Outside European office hours:")]
    public void Heading(string? input, string expected) => Assert.Equal(expected, MeetingOffers.Heading(input));

    [Fact]
    public void HeadingLength()
    {
        Assert.Equal(new string('a', 80) + ":", MeetingOffers.Heading(new string('a', 80)));
        Assert.Equal(MeetingOffers.OutsideHoursHeading, MeetingOffers.Heading(new string('a', 81)));
    }

    // ---------------------------------------------------------------- M21.2

    private static TimeZoneInfo Fixed(string id, double hours) =>
        TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(hours), id, id);

    private static readonly OfferZone ET = new("America/New_York", Fixed("ET", -5), "ET", false);
    private static readonly OfferZone CET = new("Europe/Berlin", BER, "CET", true);
    private static readonly OfferZone JST = new("Asia/Tokyo", Fixed("JST", 9), "JST", false);

    private static DateTime T(int day, int h, int m = 0) => new(2025, 12, day, h, m, 0);
    private static TimeRange TR(int day, int h1, int h2) => new(T(day, h1), T(day, h2));
    private static OwnerCalendar Known() => OwnerCalendar.FromFreeBusy("", new DateTime(2025, 12, 1), 15);

    [Fact]
    public void FormatLineMultiZone()
    {
        Assert.Equal("1. Tue 12/2  10:00–11:00 PT  (13:00–14:00 ET, 19:00–20:00 CET)",
            MeetingOffers.FormatLine(1, TR(2, 10, 11), "PT",
                [new ZonedTime(TR(2, 13, 14), "ET"), new ZonedTime(TR(2, 19, 20), "CET")]));
        Assert.Equal("2. Tue 12/2  17:00–18:00 PT  (Wed 10:00–11:00 JST)",
            MeetingOffers.FormatLine(2, TR(2, 17, 18), "PT", [new ZonedTime(TR(3, 10, 11), "JST")]));
        Assert.Equal("3. Tue 12/2  15:30–16:30 PT  (Wed 00:30–01:30 CET)",
            MeetingOffers.FormatLine(3, new TimeRange(T(2, 15, 30), T(2, 16, 30)), "PT",
                [new ZonedTime(new TimeRange(T(3, 0, 30), T(3, 1, 30)), "CET")]));
        Assert.Equal("1. Tue 12/2  10:00–11:00", MeetingOffers.FormatLine(1, TR(2, 10, 11), " ", Array.Empty<ZonedTime>()));
        Assert.Throws<ArgumentException>(() =>
            MeetingOffers.FormatLine(1, TR(2, 10, 11), "PT", [new ZonedTime(TR(2, 13, 14), " ")]));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    public void DayCapValues(int count, int cap) => Assert.Equal(cap, MeetingOffers.DayCap(count));

    [Fact]
    public void DayCapZeroThrows() => Assert.Throws<ArgumentOutOfRangeException>(() => MeetingOffers.DayCap(0));

    private static List<TimeRange> Slots(int day, int count, int firstHour = 8, int step = 2) =>
        Enumerable.Range(0, count).Select(k => new TimeRange(new DateTime(2025, 11, day, firstHour + k * step, 0, 0),
            new DateTime(2025, 11, day, firstHour + k * step + 1, 0, 0))).ToList();

    private static OwnerCalendar BusyBefore(IEnumerable<TimeRange> slots) =>
        Owner(slots.Select(s => new TimeRange(s.Start.AddHours(-1), s.Start)), []);

    [Fact]
    public void SelectListsNoCapEqualsOldSelect()
    {
        var all = Slots(18, 4).Concat(Slots(19, 4)).Concat(Slots(20, 4)).ToList();
        var owner = Owner([R(D(18, 9), D(18, 10)), R(D(19, 13), D(19, 14))], [R(D(20, 9), D(20, 10))]);
        var inH = all.Where((_, i) => i % 3 != 0).ToList();
        var outH = all.Where((_, i) => i % 3 == 0).Append(R(D(18, 8, 30), D(18, 9, 30))).ToList();
        var main = MeetingOffers.Select(inH, owner, 10);
        var second = MeetingOffers.Select(outH, owner, 10 - main.Count, main.Select(m => m.Range).ToList());
        var (m2, s2) = MeetingOffers.SelectLists(inH, outH, owner, 10, null);
        Assert.Equal(main.Select(x => x.Range), m2.Select(x => x.Range));
        Assert.Equal(second.Select(x => x.Range), s2.Select(x => x.Range));
    }

    [Fact]
    public void SelectListsCapSpreadsDays()
    {
        var tue = Slots(18, 6);
        var wed = new List<TimeRange> { R(D(19, 10), D(19, 11)), R(D(19, 13), D(19, 14)) };
        var (main, second) = MeetingOffers.SelectLists(tue.Concat(wed).ToList(), [], BusyBefore(tue), 5, 3);
        Assert.Empty(second);
        Assert.Equal(3, main.Count(x => x.Range.Start.Day == 18));
        Assert.Equal(2, main.Count(x => x.Range.Start.Day == 19));
        Assert.Equal([18, 18, 18, 19, 19], main.Select(x => x.Range.Start.Day).ToArray());
    }

    [Fact]
    public void SelectListsOneDayFallsBackToUncapped()
    {
        var tue = Slots(18, 6);
        var (main, _) = MeetingOffers.SelectLists(tue, [], BusyBefore(tue), 5, 3);
        Assert.Equal(5, main.Count);
    }

    [Fact]
    public void SelectListsFewOnSecondDay()
    {
        var tue = Slots(18, 6);
        var (main, _) = MeetingOffers.SelectLists(tue.Append(R(D(19, 10), D(19, 11))).ToList(), [], BusyBefore(tue), 5, 3);
        Assert.Equal(4, main.Count(x => x.Range.Start.Day == 18));
        Assert.Equal(1, main.Count(x => x.Range.Start.Day == 19));
    }

    [Fact]
    public void SelectListsOfficeHoursFirst()
    {
        var (main, second) = MeetingOffers.SelectLists(Slots(18, 5), Slots(19, 3), Owner([], []), 5, 3);
        Assert.Equal(5, main.Count);
        Assert.All(main, x => Assert.Equal(18, x.Range.Start.Day));
        Assert.Empty(second);
    }

    [Fact]
    public void SelectListsCapCountedAcrossLists()
    {
        var inH = Slots(18, 2);
        var outH = Slots(18, 4, 12).Concat(Slots(20, 2)).ToList();
        var (main, second) = MeetingOffers.SelectLists(inH, outH, Owner([], []), 5, 3);
        Assert.Equal(2, main.Count);
        Assert.Equal([18, 20, 20], second.Select(x => x.Range.Start.Day).ToArray());
    }

    [Fact]
    public void SelectListsOverlapAcrossListsPrevented()
    {
        var (main, second) = MeetingOffers.SelectLists([R(D(18, 10), D(18, 11))], [R(D(18, 10, 30), D(18, 11, 30))],
            Owner([], []), 2, null);
        Assert.Single(main);
        Assert.Empty(second);
    }

    [Fact]
    public void SelectListsValidates()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MeetingOffers.SelectLists([], [], Owner([], []), 0, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => MeetingOffers.SelectLists([], [], Owner([], []), 1, 0));
    }

    [Fact]
    public void BuildTwoZonesRequiresBoth()
    {
        var set = MeetingOffers.Build([TR(2, 8, 11)], Known(), 60, 3, PT, null,
            new MeetingOfferOptions([], [ET, CET], false));
        Assert.Equal(["ET", "CET"], set.ShownZones.Select(z => z.Label!).ToArray());
        Assert.False(set.OutsideHoursIsEuropean);
        var o = Assert.Single(set.Main);
        Assert.Equal("1. Tue 12/2  08:00–09:00 PT  (11:00–12:00 ET, 17:00–18:00 CET)", o.Line);
        Assert.Equal(2, o.Zones.Count);
        Assert.True(set.CetShown);
        Assert.NotEmpty(set.OutsideHours);
        Assert.Contains("\n\nOutside office hours in some time zones:\n", set.ToText());
    }

    [Fact]
    public void BuildEuropeanOnlyHeading()
    {
        var set = MeetingOffers.Build([TR(2, 8, 11)], Known(), 60, 3, PT, null,
            new MeetingOfferOptions([], [CET], false));
        Assert.True(set.OutsideHoursIsEuropean);
        Assert.Contains("\n\nOutside European office hours:\n", set.ToText());
    }

    [Fact]
    public void BuildSpreadDaysAppliesCap()
    {
        TimeRange[] blocks = [TR(2, 8, 14), TR(3, 10, 11)];
        var spread = MeetingOffers.Build(blocks, OwnerCalendar.Unknown, 60, 4, PT, null,
            new MeetingOfferOptions([], [], true));
        var plain = MeetingOffers.Build(blocks, OwnerCalendar.Unknown, 60, 4, PT, null,
            new MeetingOfferOptions([], [], false));
        Assert.Contains(spread.Main, o => o.Range.Start.Day == 3);
        Assert.DoesNotContain(plain.Main, o => o.Range.Start.Day == 3);
    }

    [Fact]
    public void BuildOldOverloadCetMissing()
    {
        var set = MeetingOffers.Build([TR(2, 8, 11)], OwnerCalendar.Unknown, 60, 2, PT, null, true, null);
        Assert.True(set.CetMissing);
        Assert.False(set.CetShown);
        Assert.Empty(set.ShownZones);
        Assert.Empty(set.OutsideHours);
        Assert.All(set.Main, o => Assert.Empty(o.Zones));
    }

    [Fact]
    public void BuildOwnerInSameZoneShowsNoZones()
    {
        var set = MeetingOffers.Build([TR(2, 8, 11)], Known(), 60, 3, BER, null, new MeetingOfferOptions([], [CET], false));
        Assert.Empty(set.ShownZones);
        Assert.Empty(set.OutsideHours);
    }

    [Fact]
    public void BuildDayEdgeRanksFirst()
    {
        var owner = Known().WithWorkHours(8, 17);
        var set = MeetingOffers.Build([TR(2, 8, 12)], owner, 60, 1, PT, null, MeetingOfferOptions.None);
        var o = Assert.Single(set.Main);
        Assert.Equal(MeetingTier.DayEdge, o.Tier);
        Assert.Equal(T(2, 8), o.Range.Start);
    }

    [Fact]
    public void HeadingWithFallback()
    {
        Assert.Equal("Fallback:", MeetingOffers.Heading(null, "Fallback:"));
        Assert.Equal("Fallback:", MeetingOffers.Heading("123", "Fallback:"));
        Assert.Throws<ArgumentException>(() => MeetingOffers.Heading("x", " "));
    }
}
