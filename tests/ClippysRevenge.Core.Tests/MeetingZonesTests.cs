namespace ClippysRevenge.Core.Tests;

public class MeetingZonesTests
{
    private static readonly TimeZoneInfo PT = TestZones.Pacific();
    private static readonly DateTime T0 = new(2025, 12, 2, 10, 0, 0);

    private static OfferZone Z(string id, double hours, string? label, bool european = false) =>
        new(id, TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(hours), id, id), label, european);

    private static readonly OfferZone ET = Z("America/New_York", -5, "ET");
    private static readonly OfferZone CET = Z("Europe/Berlin", 1, "CET", true);
    private static readonly OfferZone JST = Z("Asia/Tokyo", 9, "JST");
    private static readonly OfferZone UK = Z("Europe/London", 0, "UK", true);
    private static readonly OfferZone IST = Z("Asia/Kolkata", 5.5, "IST");

    private static string[] Ids(IEnumerable<OfferZone> z) => z.Select(x => x.ZoneId).ToArray();

    [Fact]
    public void AttendeeZonesDedupedAndSortedByOffset() =>
        Assert.Equal(["America/New_York", "Europe/Berlin"], Ids(OfferZones.Choose([], [ET, CET, ET], PT, T0)));

    [Fact]
    public void ZoneOnOwnerOffsetDropped() =>
        Assert.Empty(OfferZones.Choose([], [Z("Other/Pacific", -8, "X")], PT, T0));

    [Fact]
    public void SameOffsetKeepsFirstOnly() =>
        Assert.Equal(["Europe/Berlin"], Ids(OfferZones.Choose([], [CET, Z("Fixed/Plus1", 1, null)], PT, T0)));

    [Fact]
    public void ForcedFirstThenAttendeesUpToThree() =>
        Assert.Equal(["America/New_York", "Europe/Berlin", "Asia/Tokyo"],
            Ids(OfferZones.Choose([JST], [ET, CET, UK, IST], PT, T0)));

    [Fact]
    public void AttendeesOrderedByCount() =>
        Assert.Equal(["America/New_York", "Europe/London", "Asia/Tokyo"],
            Ids(OfferZones.Choose([JST, UK], [CET, ET, ET], PT, T0)));

    [Fact]
    public void ForcedDuplicateIdsDeduped() =>
        Assert.Single(OfferZones.Choose([JST, JST], [], PT, T0));

    [Fact]
    public void ToZoneConvertsAndLabels()
    {
        var ber = TestZones.Berlin();
        var z = OfferZones.ToZone(new TimeRange(T0, T0.AddHours(1)), PT, new OfferZone("Europe/Berlin", ber, "CET", true));
        Assert.Equal(new TimeRange(new DateTime(2025, 12, 2, 19, 0, 0), new DateTime(2025, 12, 2, 20, 0, 0)), z.Range);
        Assert.Equal("CET", z.Label);

        var july = new DateTime(2025, 7, 15, 10, 0, 0);
        var pdt = TestZones.PacificDst();
        var zj = OfferZones.ToZone(new TimeRange(july, july.AddHours(1)), pdt, new OfferZone("Europe/Berlin", ber, "CET", true));
        Assert.Equal("CET", zj.Label);
        Assert.Equal(19, zj.Range.Start.Hour);

        var plus8 = OfferZones.ToZone(new TimeRange(T0, T0.AddHours(1)), PT, Z("Fixed/Plus8", 8, null));
        Assert.Equal("UTC+8", plus8.Label);
    }
}