using ClippysRevenge.Core;

namespace ClippysRevenge.Core.Tests;

public class ZoneTableTests
{
    public static IEnumerable<object[]> KnownIds() => ZoneTable.Known.Select(k => new object[] { k.IanaId });

    [Theory]
    [MemberData(nameof(KnownIds))]
    public void EveryKnownRowResolves(string id) => Assert.NotNull(ZoneTable.Resolve(id));

    [Fact]
    public void Known_Basics()
    {
        Assert.Equal(56, ZoneTable.Known.Count);
        Assert.Equal("MT", ZoneTable.Label("America/Phoenix"));
        Assert.Null(ZoneTable.Label("Asia/Shanghai"));
        Assert.Null(ZoneTable.Label("UTC+08:00"));
        Assert.True(ZoneTable.IsEuropean("Europe/London"));
        Assert.True(ZoneTable.IsEuropean("Atlantic/Reykjavik"));
        Assert.False(ZoneTable.IsEuropean("Asia/Tokyo"));
        Assert.False(ZoneTable.IsEuropean("UTC+01:00"));
    }

    [Fact]
    public void FixedId_RoundTrip()
    {
        Assert.Equal("UTC+05:30", ZoneTable.FixedId(TimeSpan.FromMinutes(330)));
        Assert.Equal("UTC-03:00", ZoneTable.FixedId(TimeSpan.FromMinutes(-180)));
        Assert.Equal("UTC+00:00", ZoneTable.FixedId(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => ZoneTable.FixedId(TimeSpan.FromHours(15)));
        Assert.Equal(TimeSpan.FromMinutes(330), ZoneTable.Resolve("UTC+05:30")!.BaseUtcOffset);
        Assert.True(ZoneTable.TryParseFixedId("UTC-03:00", out var o));
        Assert.Equal(TimeSpan.FromHours(-3), o);
        Assert.False(ZoneTable.TryParseFixedId("UTC+14:30", out _));
        Assert.False(ZoneTable.TryParseFixedId("UTC+5:30", out _));
    }

    [Theory]
    [InlineData("bob@acme.co.uk", "Europe/London")]
    [InlineData("acme.de", "Europe/Berlin")]
    [InlineData("acme.fi", "Europe/Helsinki")]
    [InlineData("acme.jp", "Asia/Tokyo")]
    [InlineData("ACME.DE.", "Europe/Berlin")]
    [InlineData("acme.com", null)]
    [InlineData("acme.co", null)]
    [InlineData("acme.us", null)]
    [InlineData("acme.me", null)]
    [InlineData("acme.io", null)]
    [InlineData("acme.gg", null)]
    [InlineData(null, null)]
    public void TldZone(string? input, string? expected) => Assert.Equal(expected, ZoneTable.TldZone(input));

    [Theory]
    [InlineData("pt", "America/Los_Angeles")]
    [InlineData("MT", "America/Denver")]
    [InlineData("WET", "Europe/Lisbon")]
    [InlineData("CET", "Europe/Berlin")]
    [InlineData("GMT", "UTC+00:00")]
    [InlineData("UTC+5:30", "UTC+05:30")]
    [InlineData("gmt-3", "UTC-03:00")]
    [InlineData("UTC+08:00", "UTC+08:00")]
    [InlineData("Asia/Tokyo", "Asia/Tokyo")]
    [InlineData("europe/berlin", "Europe/Berlin")]
    [InlineData("AMERICA/new_york", "America/New_York")]
    public void TryParseUserZone_Ok(string text, string expected)
    {
        Assert.True(ZoneTable.TryParseUserZone(text, out var id));
        Assert.Equal(expected, id);
    }

    [Theory]
    [InlineData("UTC+15")]
    [InlineData("UTC+5:60")]
    [InlineData("UTC+14:30")]
    [InlineData("Mars/Olympus")]
    [InlineData("PST8")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseUserZone_Rejected(string? text) => Assert.False(ZoneTable.TryParseUserZone(text, out _));

    [Fact]
    [Trait("os", "windows")]
    public void TryParseUserZone_WindowsId()
    {
        Assert.True(ZoneTable.TryParseUserZone("Tokyo Standard Time", out var id));
        Assert.Equal("Asia/Tokyo", id);
    }

    [Fact]
    public void Resolve_Unknown_IsNullAndCached()
    {
        Assert.Null(ZoneTable.Resolve("nonsense"));
        Assert.Null(ZoneTable.Resolve("nonsense"));
        Assert.Null(ZoneTable.Resolve(null));
    }
}
