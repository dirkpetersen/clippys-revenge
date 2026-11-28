using ClippysRevenge.Core;

namespace ClippysRevenge.Core.Tests;

public class ZoneInferenceTests
{
    private static ZoneObservation Obs(int? minutes, string date) =>
        new(minutes, DateTimeOffset.Parse(date + "T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

    private static List<ZoneObservation> Many(int minutes, params string[] dates) =>
        dates.Select(d => Obs(minutes, d)).ToList();

    [Theory]
    [InlineData("Date: Tue, 18 Nov 2025 10:00:00 -0800\r\n", -480)]
    [InlineData("Date: Tue, 18 Nov 2025 10:00:00 +0530\r\n", 330)]
    [InlineData("Date: Tue, 18 Nov 2025 10:00:00 GMT\r\n", 0)]
    [InlineData("Date: Tue, 18 Nov 2025 10:00:00 -0000\r\n", null)]
    [InlineData("Subject: hi\r\n", null)]
    [InlineData(null, null)]
    public void DateOffsetMinutes(string? headers, int? expected) =>
        Assert.Equal(expected, ZoneInference.DateOffsetMinutes(headers));

    [Fact]
    public void LosAngeles()
    {
        var o = Many(-480, "2026-01-10", "2026-01-20", "2026-02-05");
        o.AddRange(Many(-420, "2026-07-01", "2026-07-10"));
        var r = ZoneInference.Infer(o, null);
        Assert.Equal(new InferredZone("America/Los_Angeles", 5), r);
    }

    [Fact]
    public void Phoenix() =>
        Assert.Equal("America/Phoenix",
            ZoneInference.Infer(Many(-420, "2026-01-10", "2026-01-20", "2026-07-01", "2026-07-10"), null)!.ZoneId);

    [Fact]
    public void SummerOnly_IsLosAngeles() =>
        Assert.Equal("America/Los_Angeles",
            ZoneInference.Infer(Many(-420, "2026-07-01", "2026-07-05", "2026-07-10"), null)!.ZoneId);

    [Fact]
    public void Berlin()
    {
        var o = Many(60, "2026-01-10", "2026-01-20");
        o.AddRange(Many(120, "2026-07-01", "2026-07-10"));
        Assert.Equal("Europe/Berlin", ZoneInference.Infer(o, null)!.ZoneId);
    }

    [Fact]
    public void ZerosIgnored()
    {
        var o = Many(0, "2026-01-01", "2026-01-02", "2026-01-03", "2026-01-04", "2026-01-05", "2026-01-06",
            "2026-01-07", "2026-01-08", "2026-01-09", "2026-01-10");
        o.AddRange(Many(-300, "2026-01-11", "2026-01-12"));
        Assert.Null(ZoneInference.Infer(o, null));
    }

    [Fact]
    public void TwoUsable_IsNull() =>
        Assert.Null(ZoneInference.Infer(Many(-300, "2026-01-10", "2026-01-11"), null));

    [Fact]
    public void Noise()
    {
        var o = Many(-300, "2026-01-10", "2026-01-11", "2026-01-12", "2026-01-13");
        o.AddRange(Many(60, "2026-01-14"));
        Assert.Equal("America/New_York", ZoneInference.Infer(o, null)!.ZoneId);

        var p = Many(-300, "2026-01-10", "2026-01-11", "2026-01-12");
        p.AddRange(Many(60, "2026-01-14", "2026-01-15"));
        Assert.Null(ZoneInference.Infer(p, null));
    }

    [Fact]
    public void Tokyo_TldBreaksTie()
    {
        var o = Many(540, "2026-01-10", "2026-01-11", "2026-01-12");
        Assert.Equal("Asia/Tokyo", ZoneInference.Infer(o, "Asia/Tokyo")!.ZoneId);
        Assert.Equal("UTC+09:00", ZoneInference.Infer(o, null)!.ZoneId);
    }

    [Fact]
    public void SouthAfrica()
    {
        var o = Many(120, "2026-01-10", "2026-01-11", "2026-01-12");
        Assert.Equal("Africa/Johannesburg", ZoneInference.Infer(o, "Africa/Johannesburg")!.ZoneId);
        Assert.Equal("Europe/Helsinki", ZoneInference.Infer(o, null)!.ZoneId);
    }

    [Fact]
    public void Sydney()
    {
        var o = Many(660, "2026-01-10", "2026-01-20");
        o.AddRange(Many(600, "2026-07-01", "2026-07-10"));
        Assert.Equal("Australia/Sydney", ZoneInference.Infer(o, null)!.ZoneId);
    }

    [Fact]
    public void Kolkata() =>
        Assert.Equal("Asia/Kolkata", ZoneInference.Infer(Many(330, "2026-01-10", "2026-01-11", "2026-07-12"), null)!.ZoneId);

    [Fact]
    public void NullObservations_Throws() =>
        Assert.Throws<ArgumentNullException>(() => ZoneInference.Infer(null!, null));
}

public class ZoneSamplingTests
{
    private static ZoneSampleRow R(long id, string date) =>
        new(id, "e" + id, DateTimeOffset.Parse(date + "T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

    private static readonly IReadOnlyList<ZoneSampleRow> Rows =
    [
        R(5, "2026-10-01"), R(1, "2026-11-20"), R(4, "2026-08-15"), R(2, "2026-11-10"),
        R(6, "2026-10-25"), R(3, "2026-11-05"),
    ];

    [Fact]
    public void Pick_Spreads()
    {
        Assert.Equal([1L, 6, 4, 2], ZoneSampling.Pick(Rows, 4).Select(r => r.EmailId));
        Assert.Equal([1L, 6, 4, 2, 5, 3], ZoneSampling.Pick(Rows, 10).Select(r => r.EmailId));
        Assert.Empty(ZoneSampling.Pick(Rows, 0));
    }

    [Fact]
    public void Pick_SameTime_HigherIdFirst() =>
        Assert.Equal([9L, 3], ZoneSampling.Pick([R(3, "2026-11-20"), R(9, "2026-11-20")], 2).Select(r => r.EmailId));
}
