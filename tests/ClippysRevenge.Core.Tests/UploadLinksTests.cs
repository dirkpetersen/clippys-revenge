using ModelContextProtocol;

namespace ClippysRevenge.Core.Tests;

/// <summary>SPEC 32.1-32.3: the upload link store, its texts, the result and the tool.</summary>
public sealed class UploadLinksTests : IDisposable
{
    private readonly ManualTimeProvider _time = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "clippy-up-" + Guid.NewGuid().ToString("N"));
    private readonly UploadLinks _links;

    public UploadLinksTests()
    {
        Directory.CreateDirectory(_root);
        _links = new UploadLinks(new UploadLinksOptions { Time = _time, AttachmentDir = () => _root });
    }

    public void Dispose()
    {
        _links.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    // ---- store ----

    [Fact]
    public void Create_BuildsTokenFolderAndAttachAs_WithoutTouchingTheDisk()
    {
        var link = _links.Create(_root, "report.xlsx");
        Assert.True(AttachmentLinks.IsWellFormedToken(link.Token));
        Assert.Equal(_root, link.Root);
        Assert.Equal(Path.Combine(_root, "uploads"), Path.GetDirectoryName(link.Folder));
        Assert.True(UploadLinks.IsUploadFolderName(Path.GetFileName(link.Folder)));
        Assert.Equal(Path.Combine(link.Folder, "report.xlsx"), link.AttachAs);
        Assert.Equal(ManualTimeProvider.T0 + TimeSpan.FromMinutes(10), link.ExpiresAt);
        Assert.False(Directory.Exists(Path.Combine(_root, "uploads")));
        Assert.Equal("UploadLink", link.ToString());
    }

    [Fact]
    public void Create_GivesEachLinkItsOwnFolderAndToken()
    {
        var a = _links.Create(_root, "a.txt");
        var b = _links.Create(_root, "a.txt");
        Assert.NotEqual(a.Token, b.Token);
        Assert.NotEqual(a.Folder, b.Folder);
    }

    [Fact]
    public void Create_RefusesARootThatIsNotFullyQualified()
    {
        Assert.Throws<ArgumentException>(() => _links.Create("relative", "a.txt"));
        Assert.Throws<ArgumentException>(() => _links.Create(_root, " "));
    }

    [Fact]
    public void TryConsume_IsSingleUse()
    {
        var link = _links.Create(_root, "a.txt");
        Assert.Same(link, _links.TryConsume(link.Token));
        Assert.Null(_links.TryConsume(link.Token));
        Assert.Null(_links.TryConsume("short"));
        Assert.Null(_links.TryConsume(null));
    }

    [Fact]
    public void TryConsume_ConcurrentCallsHaveOneWinner()
    {
        var link = _links.Create(_root, "a.txt");
        var wins = 0;
        Parallel.For(0, 16, _ =>
        {
            if (_links.TryConsume(link.Token) is not null) Interlocked.Increment(ref wins);
        });
        Assert.Equal(1, wins);
    }

    [Fact]
    public void TryConsume_ExpiredLinkIsGone()
    {
        var link = _links.Create(_root, "a.txt");
        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.Null(_links.TryConsume(link.Token));
        Assert.Equal(0, _links.OpenCount);
    }

    [Fact]
    public void OpenLimit_TenLinks()
    {
        for (var i = 0; i < 10; i++) _links.Create(_root, "a.txt");
        Assert.Equal(UploadTexts.TooManyOpen, Assert.Throws<McpException>(() => _links.Create(_root, "a.txt")).Message);
        _time.Advance(TimeSpan.FromMinutes(10));
        // Expired links don't count, but the 10 creations are still in the rate window until it passes.
        Assert.Equal(0, _links.OpenCount);
    }

    [Fact]
    public void RateLimit_TwentyPerTenMinutes_AndClearDoesNotResetIt()
    {
        for (var i = 0; i < 20; i++)
        {
            var l = _links.Create(_root, "a.txt");
            _links.TryConsume(l.Token);
            _time.Advance(TimeSpan.FromSeconds(10));
        }
        _links.Clear();
        var m = Assert.Throws<McpException>(() => _links.Create(_root, "a.txt")).Message;
        // The oldest creation leaves the window 10 min after T0; now is T0 + 200 s, so 6.67 min -> 7.
        Assert.Equal(UploadTexts.RateLimited(7), m);
        _time.Advance(TimeSpan.FromMinutes(7));
        _links.Create(_root, "a.txt");
    }

    [Fact]
    public void Clear_ForgetsLinks_KeepsFiles()
    {
        var link = _links.Create(_root, "a.txt");
        Directory.CreateDirectory(link.Folder);
        File.WriteAllText(link.AttachAs, "x");
        _links.Clear();
        Assert.Null(_links.TryConsume(link.Token));
        Assert.True(File.Exists(link.AttachAs));
    }

    [Fact]
    public void Remove_DropsTheLink_ButKeepsItsRateSlot()
    {
        var first = _links.Create(_root, "a.txt");
        _links.Remove(first);
        Assert.Null(_links.TryConsume(first.Token));
        for (var i = 0; i < 19; i++) _links.Remove(_links.Create(_root, "a.txt"));
        Assert.Equal(0, _links.OpenCount);
        Assert.StartsWith("Too many upload links", Assert.Throws<McpException>(() => _links.Create(_root, "a.txt")).Message);
    }

    [Theory]
    [InlineData("report.xlsx", "report.xlsx")]
    [InlineData("/home/me/work/report.xlsx", "report.xlsx")]
    [InlineData(@"C:\Users\me\report.xlsx", "report.xlsx")]
    [InlineData("a:b?.txt", "a_b_.txt")]
    [InlineData("..", "attachment")]
    [InlineData(" CON.txt ", "_CON.txt")]
    public void SafeName_TakesTheLastSegment(string input, string expected) =>
        Assert.Equal(expected, UploadLinks.SafeName(input));

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("dir/")]
    public void SafeName_BlankIsNull(string? input) => Assert.Null(UploadLinks.SafeName(input));

    [Fact]
    public void FolderNames()
    {
        Assert.True(UploadLinks.IsUploadFolderName(UploadLinks.NewFolderName()));
        Assert.False(UploadLinks.IsUploadFolderName("0123456789ABCDEF"));
        Assert.False(UploadLinks.IsUploadFolderName("0123456789abcde"));
        Assert.False(UploadLinks.IsUploadFolderName(null));
    }

    // ---- 24-hour cleanup ----

    private string Folder(string name, DateTime createdUtc, bool withFile = true)
    {
        var d = Path.Combine(_root, "uploads", name);
        Directory.CreateDirectory(d);
        if (withFile) File.WriteAllText(Path.Combine(d, "f.txt"), "x");
        Directory.SetLastWriteTimeUtc(d, createdUtc);
        return d;
    }

    [Fact]
    public void Cleanup_RemovesOnlyOldHexFolders()
    {
        var now = DateTimeOffset.UtcNow;
        var old = Folder("0123456789abcdef", now.UtcDateTime.AddHours(-25));
        var oldEmpty = Folder("1123456789abcdef", now.UtcDateTime.AddHours(-25), withFile: false);
        var fresh = Folder("2123456789abcdef", now.UtcDateTime.AddHours(-23));
        var other = Folder("keep-me", now.UtcDateTime.AddHours(-48));
        var loose = Path.Combine(_root, "uploads", "loose.txt");
        File.WriteAllText(loose, "x");

        Assert.Equal(2, _links.CleanUpOldUploads(_root, now));

        Assert.False(Directory.Exists(old));
        Assert.False(Directory.Exists(oldEmpty));
        Assert.True(Directory.Exists(fresh));
        Assert.True(Directory.Exists(other));
        Assert.True(File.Exists(loose));
        Assert.True(Directory.Exists(Path.Combine(_root, "uploads")));
    }

    [Fact]
    public void Cleanup_LeavesAFolderWithASubfolder()
    {
        var now = DateTimeOffset.UtcNow;
        var old = Folder("0123456789abcdef", now.UtcDateTime.AddHours(-30));
        Directory.CreateDirectory(Path.Combine(old, "sub"));
        Directory.SetLastWriteTimeUtc(old, now.UtcDateTime.AddHours(-30));
        Assert.Equal(0, _links.CleanUpOldUploads(_root, now));
        Assert.True(Directory.Exists(Path.Combine(old, "sub")));
        Assert.False(File.Exists(Path.Combine(old, "f.txt")));
    }

    [Fact]
    public void Cleanup_MissingUploadsFolderOrNoRoot_DoesNothing()
    {
        Assert.Equal(0, _links.CleanUpOldUploads(_root, DateTimeOffset.UtcNow));
        using var none = new UploadLinks(new UploadLinksOptions { AttachmentDir = () => null });
        Assert.Equal(0, none.CleanUpOldUploads());
        using var bad = new UploadLinks(new UploadLinksOptions { AttachmentDir = () => throw new InvalidOperationException() });
        Assert.Equal(0, bad.CleanUpOldUploads());
    }

    [Fact]
    public void Cleanup_SkipsALinkedUploadsFolder()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "symbolic links need extra rights on Windows");
        var target = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(Path.Combine(target, "0123456789abcdef"));
        File.WriteAllText(Path.Combine(target, "0123456789abcdef", "f.txt"), "x");
        Directory.SetLastWriteTimeUtc(Path.Combine(target, "0123456789abcdef"), DateTime.UtcNow.AddDays(-3));
        Directory.CreateSymbolicLink(Path.Combine(_root, "uploads"), target);
        Assert.Equal(0, _links.CleanUpOldUploads(_root, DateTimeOffset.UtcNow));
        Assert.True(File.Exists(Path.Combine(target, "0123456789abcdef", "f.txt")));
    }

    [Fact]
    public void Cleanup_SkipsLinkedHexFoldersAndLinkedFiles()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "symbolic links need extra rights on Windows");
        var outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(outside);
        var precious = Path.Combine(outside, "precious.txt");
        File.WriteAllText(precious, "x");
        var old = DateTime.UtcNow.AddDays(-3);

        Directory.CreateDirectory(Path.Combine(_root, "uploads"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "uploads", "aaaaaaaaaaaaaaaa"), outside);

        var real = Folder("bbbbbbbbbbbbbbbb", old, withFile: false);
        File.CreateSymbolicLink(Path.Combine(real, "link.txt"), precious);
        Directory.SetLastWriteTimeUtc(real, old);

        _links.CleanUpOldUploads(_root, DateTimeOffset.UtcNow);

        Assert.True(File.Exists(precious));
        Assert.True(Directory.Exists(real));   // the linked file was left, so the folder isn't empty
    }

    // ---- texts and result ----

    private const string Url = "http://127.0.0.1:8765/uploads/abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ";

    [Fact]
    public void Curl_IsTheTokenLoopWithUpload()
    {
        Assert.Equal(
            "(" + LinkTexts.TokenFromClaudeConfig + "; for k in \"$t\" \"$CLIPPY_TOKEN\"; do [ -n \"$k\" ] && curl -fsS -H \"Authorization: Bearer $k\" -T 'a.pdf' '"
            + Url + "' && exit 0; done; exit 1)",
            UploadTexts.Curl("a.pdf", Url));
        Assert.Throws<ArgumentException>(() => UploadTexts.Curl("it's.pdf", Url));
    }

    [Fact]
    public void DownloadNoteIsUnchanged()
    {
        Assert.StartsWith("One download only; the link expires in 10 minutes. The command tries Clippy's token", LinkTexts.Note(9123));
        Assert.Equal("One download only; the link expires in 10 minutes. " + LinkTexts.TokenAndConnectionHelp(9123), LinkTexts.Note(9123));
    }

    [Fact]
    public void Note_Pinned()
    {
        Assert.Equal(
            "Run the command in the folder that holds the file, or put the file's path in place of 'a.pdf' after -T. " +
            "When it prints attach_as, pass that path in attachments of create_draft or reply_draft. " +
            "One upload only, up to 25 MB; the link expires in 10 minutes. " +
            LinkTexts.TokenAndConnectionHelp(9123) +
            " If curl fails with 413, the file is over 25 MB; with 404, the link was already used or has expired: ask for a new one.",
            UploadTexts.Note(9123, "a.pdf"));
        Assert.Contains("ssh -N -L 9123:127.0.0.1:9123", UploadTexts.Note(9123, "a.pdf"));
        Assert.Throws<ArgumentOutOfRangeException>(() => UploadTexts.Note(0, "a.pdf"));
    }

    [Fact]
    public void ToolDescription_SaysWhenAndHow()
    {
        foreach (var part in new[] { "WSL", "another computer", "attach_as", "create_draft", "reply_draft", "25 MB", "10 minutes", "CLIPPY_TOKEN", "never ask the user" })
            Assert.Contains(part, UploadTexts.ToolDescription);
    }

    [Fact]
    public void ServerInstructions_MentionUploadLink()
    {
        foreach (var part in new[] { "upload_link", "attach_as", "reply_draft", "by hand" })
            Assert.Contains(part, ServerGuide.Instructions);
    }

    [Fact]
    public void Url_Shape()
    {
        var link = _links.Create(_root, "a.txt");
        Assert.Equal("http://127.0.0.1:8765/uploads/" + link.Token, UploadTexts.Url(8765, link.Token));
        Assert.Throws<ArgumentException>(() => UploadTexts.Url(8765, "bad"));
        Assert.Throws<ArgumentOutOfRangeException>(() => UploadTexts.Url(70000, link.Token));
    }

    [Fact]
    public void Result_Create()
    {
        var link = _links.Create(_root, "it's.pdf");
        var r = UploadLinkResult.Create(link, 8765, TimeZoneInfo.Utc);
        Assert.Equal("http://127.0.0.1:8765/uploads/" + link.Token, r.Url);
        Assert.Equal("it's.pdf", r.FileName);
        Assert.Equal(link.AttachAs, r.AttachAs);
        Assert.Equal(26214400, r.MaxBytes);
        Assert.Equal("2026-06-15T12:10:00+00:00", r.ExpiresAt);
        Assert.Contains("-T 'it_s.pdf' '" + r.Url + "'", r.Curl);
        Assert.StartsWith("Run the command in the folder that holds the file, or put the file's path in place of 'it_s.pdf'", r.Note);
        Assert.Equal("UploadLinkResult", r.ToString());
    }

    // ---- tool ----

    private UploadLinkTool Tool(Settings s, Func<int>? port = null) =>
        new(_links, () => s, port ?? (() => 8765), TimeZoneInfo.Utc);

    private Settings WithDir(string? dir)
    {
        var s = Settings.CreateDefault(Path.Combine(_root, "profile"));
        s.AttachmentDir = dir!;
        return s;
    }

    [Fact]
    public void Tool_ReturnsALinkUnderTheAttachmentFolder()
    {
        var r = Tool(WithDir(_root)).Create("/tmp/work/report.xlsx");
        Assert.Equal("report.xlsx", r.FileName);
        Assert.StartsWith(Path.Combine(_root, "uploads") + Path.DirectorySeparatorChar, r.AttachAs);
        Assert.EndsWith(Path.DirectorySeparatorChar + "report.xlsx", r.AttachAs);
        Assert.Equal(1, _links.OpenCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("folder/")]
    public void Tool_BlankFilename(string? name) =>
        Assert.Equal(UploadTexts.FilenameRequired, Assert.Throws<McpException>(() => Tool(WithDir(_root)).Create(name)).Message);

    [Theory]
    [InlineData("")]
    [InlineData("relative\\dir")]
    public void Tool_NoAttachmentFolder(string dir) =>
        Assert.Equal(UploadTexts.NoAttachmentDir, Assert.Throws<McpException>(() => Tool(WithDir(dir)).Create("a.txt")).Message);

    [Fact]
    public void Tool_PortUnusable_RemovesTheLink()
    {
        var m = Assert.Throws<McpException>(() => Tool(WithDir(_root), () => 0).Create("a.txt")).Message;
        Assert.Equal(UploadTexts.ServerNotRunning, m);
        Assert.Equal(0, _links.OpenCount);
    }
}
