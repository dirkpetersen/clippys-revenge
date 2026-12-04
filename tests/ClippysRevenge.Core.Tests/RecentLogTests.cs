using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ClippysRevenge.Core.Tests;

public class RecentLogTests
{
    private static ILogger Make(RecentLogProvider p, string cat = "ClippysRevenge.Core.T") => p.CreateLogger(cat);

    [Fact]
    public void Information_IsDropped()
    {
        using var p = new RecentLogProvider();
        var l = Make(p);
        l.LogInformation("x");
        Assert.Empty(p.Snapshot());
        Assert.False(l.IsEnabled(LogLevel.Information));
        Assert.True(l.IsEnabled(LogLevel.Warning));
        Assert.False(l.IsEnabled(LogLevel.None));
    }

    [Fact]
    public void Warning_Error_Critical_Kept()
    {
        var t = new ManualTimeProvider();
        using var p = new RecentLogProvider(time: t);
        var l = Make(p, "ClippysRevenge.Core.SyncService");
        l.LogWarning("w");
        t.Advance(TimeSpan.FromSeconds(1));
        l.LogError("e");
        t.Advance(TimeSpan.FromSeconds(1));
        l.LogCritical("c");
        Make(p, "Microsoft.AspNetCore.Server.Kestrel").LogWarning("k");
        var s = p.Snapshot();
        Assert.Equal([LogLevel.Warning, LogLevel.Error, LogLevel.Critical, LogLevel.Warning], s.Select(x => x.Level));
        Assert.Equal("SyncService", s[0].Category);
        Assert.Equal(ManualTimeProvider.T0, s[0].Time);
        Assert.Equal(ManualTimeProvider.T0.AddSeconds(2), s[2].Time);
        Assert.Equal("Microsoft.AspNetCore.Server.Kestrel", s[3].Category);
    }

    [Fact]
    public void Capacity_EvictsOldest()
    {
        using var p = new RecentLogProvider(capacity: 3);
        var l = Make(p);
        for (var i = 1; i <= 5; i++) l.LogWarning("m{N}", i);
        Assert.Equal(["m3", "m4", "m5"], p.Snapshot().Select(x => x.Message));
    }

    [Fact]
    public void Capacity_Invalid_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new RecentLogProvider(capacity: 0));

    [Fact]
    public void Exception_TypeOnly()
    {
        using var p = new RecentLogProvider();
        Make(p).LogError(new InvalidOperationException("SECRET-MARKER at C:\\x"), "Sync of mailbox {Mailbox} failed.", "(own)");
        var m = Assert.Single(p.Snapshot()).Message;
        Assert.Equal("Sync of mailbox (own) failed. (InvalidOperationException)", m);
        Assert.DoesNotContain("SECRET-MARKER", m);
    }

    [Fact]
    public void Formatter_GetsNoException()
    {
        using var p = new RecentLogProvider();
        Make(p).Log(LogLevel.Error, new EventId(1), "s", new InvalidOperationException("boom"),
            (_, ex) => "f:" + (ex?.Message ?? "null"));
        Assert.Equal("f:null (InvalidOperationException)", Assert.Single(p.Snapshot()).Message);
    }

    [Fact]
    public void Scrub_Secrets()
    {
        using var p = new RecentLogProvider(() => ["tok-1234567890"]);
        Make(p).LogWarning("token tok-1234567890 and Bearer abc and sk-ant-api03-XYZ_1");
        var m = Assert.Single(p.Snapshot()).Message;
        Assert.DoesNotContain("tok-1234567890", m);
        Assert.DoesNotContain("abc", m);
        Assert.DoesNotContain("sk-ant-api03", m);
        Assert.Contains("[redacted]", m);
    }

    [Fact]
    public void Scrub_Email() =>
        Assert.Equal("from <email> failed", LogScrubber.Clean("from Alice.B+x@mail.example.org failed", []));

    [Fact]
    public void Scrub_UrlAndPath() =>
        Assert.Equal("see <link> and <path> and <path>",
            LogScrubber.Clean("see https://contoso.sharepoint.com/sites/x?y=1 and C:\\Users\\me\\file.pdf and \\\\srv\\share\\a.docx", []));

    [Fact]
    public void Scrub_UnixPath() =>
        Assert.Equal("at <path> done", LogScrubber.Clean("at /home/me/x.txt done", []));

    [Fact]
    public void Scrub_SharedMailboxKey() =>
        Assert.Equal("Sync of mailbox <email> failed.", LogScrubber.Clean("Sync of mailbox team@example.org failed.", []));

    [Fact]
    public void Scrub_ControlCharsAndWhitespace() =>
        Assert.Equal("a b c", LogScrubber.Clean("a\r\n\tb   c", []));

    [Fact]
    public void Scrub_Null() => Assert.Equal("", LogScrubber.Clean(null, []));

    [Fact]
    public void Scrub_Cut200()
    {
        var r = LogScrubber.Clean(new string('a', 500), []);
        Assert.Equal(200, r.Length);
        Assert.EndsWith("…", r);

        var s = new string('a', 199) + "\U0001F600" + "bbb";
        var r2 = LogScrubber.Clean(s, []);
        Assert.Equal(new string('a', 199) + "…", r2);
    }

    [Fact]
    public void ShortCategory_Cases()
    {
        Assert.Equal("X", LogScrubber.ShortCategory("ClippysRevenge.App.X"));
        Assert.Equal("X", LogScrubber.ShortCategory("ClippysRevenge.Core.X"));
        Assert.Equal("Other.X", LogScrubber.ShortCategory("Other.X"));
        Assert.Equal("", LogScrubber.ShortCategory(null));
    }

    [Fact]
    public void Summarize_Window()
    {
        var t = new ManualTimeProvider();
        using var p = new RecentLogProvider(time: t);
        var a = Make(p, "A");
        var b = Make(p, "B");
        t.Advance(TimeSpan.FromHours(1));
        a.LogError("old");            // now-25h after the advance below
        t.Advance(TimeSpan.FromHours(23));
        a.LogWarning("w");            // now-2h
        t.Advance(TimeSpan.FromHours(1));
        a.LogError("e");              // now-1h
        t.Advance(TimeSpan.FromMinutes(30));
        b.LogWarning("bw");           // now-30m
        t.Advance(TimeSpan.FromMinutes(30));
        var s = p.Summarize(TimeSpan.FromHours(24), 2);
        Assert.Equal(2, s.Warnings);
        Assert.Equal(1, s.Errors);
        Assert.Equal([new RecentLogCategoryCount("A", 1, 1), new RecentLogCategoryCount("B", 1, 0)], s.ByCategory);
        Assert.Equal(["bw", "e"], s.Recent.Select(x => x.Message));
        Assert.True(s.Complete);
    }

    [Fact]
    public void Summarize_Incomplete()
    {
        var t = new ManualTimeProvider();
        using var p = new RecentLogProvider(time: t, capacity: 2);
        var l = Make(p);
        l.LogWarning("1");
        l.LogWarning("2");
        l.LogWarning("3");
        Assert.False(p.Summarize(TimeSpan.FromHours(24), 5).Complete);

        var t2 = new ManualTimeProvider();
        using var p2 = new RecentLogProvider(time: t2, capacity: 2);
        var l2 = Make(p2);
        l2.LogWarning("1");
        t2.Advance(TimeSpan.FromHours(30));
        l2.LogWarning("2");
        l2.LogWarning("3");
        Assert.True(p2.Summarize(TimeSpan.FromHours(24), 5).Complete);
    }

    [Fact]
    public void Summarize_BadArgs_Throw()
    {
        using var p = new RecentLogProvider();
        Assert.Throws<ArgumentOutOfRangeException>(() => p.Summarize(TimeSpan.Zero, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.Summarize(TimeSpan.FromHours(1), -1));
    }

    [Fact]
    public void Log_NeverThrows()
    {
        using var p = new RecentLogProvider(() => throw new InvalidOperationException("x"));
        var ex = Record.Exception(() => Make(p).LogWarning("hello"));
        Assert.Null(ex);
    }

    [Fact]
    public async Task Threading()
    {
        using var p = new RecentLogProvider();
        var l = Make(p);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 1000; i++) l.LogWarning("m{N}", i);
        })));
        Assert.Equal(500, p.Snapshot().Count);
    }

    [Fact]
    public void RecentLogSource_ReadsNoExceptionDetails()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SPEC.md"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var text = File.ReadAllText(Path.Combine(dir!.FullName, "src", "ClippysRevenge.Core", "RecentLog.cs"));
        var code = SafetySourceScanTests.Strip(text, blankStrings: true, lits: null);
        Assert.DoesNotMatch(new Regex(@"\b(exception|ex|e)\s*\??\.\s*(Message|StackTrace|InnerException|Data|ToString)\b"), code);
        Assert.Contains("LogScrubber.Clean(", code);
    }
}
