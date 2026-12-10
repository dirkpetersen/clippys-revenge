using System.Net;
using System.Text.Json;
using ClippysRevenge.Core;

namespace ClippysRevenge.Core.Tests;

/// <summary>PUT /uploads/{token} on the real Kestrel host (SPEC 32.4).</summary>
public partial class McpHttpHostTests
{
    private sealed class UploadEnv : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "clippy-uploads-" + Guid.NewGuid().ToString("N"));
        public UploadLinks Uploads { get; } = new();

        public UploadEnv() => Directory.CreateDirectory(Root);

        public UploadLink Link(string name = "report.xlsx") => Uploads.Create(Root, name);

        public void Dispose()
        {
            Uploads.Dispose();
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }

    /// <summary>A body with no known length, so HttpClient sends it chunked.</summary>
    private sealed class ChunkedContent(byte[] bytes) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            for (var i = 0; i < bytes.Length; i += 65536)
                await stream.WriteAsync(bytes.AsMemory(i, Math.Min(65536, bytes.Length - i)));
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static async Task<HttpResponseMessage> Put(int port, string token, HttpContent? content, string? auth = Bearer,
        string? origin = null, string method = "PUT")
    {
        using var http = new HttpClient();
        var req = new HttpRequestMessage(new HttpMethod(method), $"http://127.0.0.1:{port}/uploads/{token}") { Content = content };
        if (auth is not null) req.Headers.TryAddWithoutValidation("Authorization", auth);
        if (origin is not null) req.Headers.TryAddWithoutValidation("Origin", origin);
        return await http.SendAsync(req, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Upload_Stores_TheBytes_AndAnswers201WithAttachAs()
    {
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link();
        var bytes = Pattern(300_000);

        using var r = await Put(f.Port, link.Token, new ByteArrayContent(bytes));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal("application/json; charset=utf-8", Header(r, "Content-Type"));
        Assert.Equal("no-store", Header(r, "Cache-Control"));
        var body = await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.EndsWith("\n", body);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(link.AttachAs, json.RootElement.GetProperty("attach_as").GetString());
        Assert.Equal("report.xlsx", json.RootElement.GetProperty("filename").GetString());
        Assert.Equal(300_000, json.RootElement.GetProperty("size").GetInt64());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(link.AttachAs, TestContext.Current.CancellationToken));
        Assert.True(await WaitFor(() => f.Hub.GetEvents().Any(e => e.Summary == UploadsEndpoint.UploadEvent)));
    }

    [Fact]
    public async Task Upload_Json_KeepsNamesReadable()
    {
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link("Bericht für Q3+Q4 'final'.xlsx");
        using var r = await Put(f.Port, link.Token, new ByteArrayContent([1]));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("\"filename\":\"Bericht für Q3+Q4 'final'.xlsx\"", body);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(link.AttachAs, json.RootElement.GetProperty("attach_as").GetString());
    }

    [Fact]
    public async Task Upload_Chunked_Works()
    {
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link();
        var bytes = Pattern(200_000);
        using var r = await Put(f.Port, link.Token, new ChunkedContent(bytes));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(link.AttachAs, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Upload_SecondPut_Is404_AndTheFileStays()
    {
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link();
        using (var r = await Put(f.Port, link.Token, new ByteArrayContent([1, 2, 3])))
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        using var again = await Put(f.Port, link.Token, new ByteArrayContent([9]));
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Equal(0, again.Content.Headers.ContentLength);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(link.AttachAs, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("malformed")]
    [InlineData("expired")]
    public async Task Upload_BadToken_Is404(string kind)
    {
        using var env = new UploadEnv();
        var time = new ManualTimeProvider();
        using var timed = new UploadLinks(new UploadLinksOptions { Time = time });
        await using var f = await Started(uploads: kind == "expired" ? timed : env.Uploads);
        var token = kind switch
        {
            "unknown" => AttachmentLinks.NewToken(),
            "malformed" => "abc",
            _ => timed.Create(env.Root, "a.txt").Token,
        };
        if (kind == "expired") time.Advance(TimeSpan.FromMinutes(11));
        using var r = await Put(f.Port, token, new ByteArrayContent([1]));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.False(Directory.Exists(Path.Combine(env.Root, "uploads")));
    }

    [Fact]
    public async Task Upload_NoStore_Is404()
    {
        await using var f = await Started();
        using var r = await Put(f.Port, AttachmentLinks.NewToken(), new ByteArrayContent([1]));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Upload_WithoutBearer_Is401_AndTheLinkStillWorks()
    {
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link();
        using (var r = await Put(f.Port, link.Token, new ByteArrayContent([1]), auth: null))
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        using (var r = await Put(f.Port, link.Token, new ByteArrayContent([1]), auth: "Bearer wrong-token"))
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        using (var r = await Put(f.Port, link.Token, new ByteArrayContent([1]), origin: "http://example.org"))
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        using var ok = await Put(f.Port, link.Token, new ByteArrayContent([7]));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("HEAD")]
    public async Task Upload_OtherMethods_Are405_AndDontUseTheLink(string method)
    {
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link();
        using (var r = await Put(f.Port, link.Token, method is "GET" or "HEAD" ? null : new ByteArrayContent([1]), method: method))
        {
            Assert.Equal(HttpStatusCode.MethodNotAllowed, r.StatusCode);
            Assert.Equal("PUT", Header(r, "Allow"));
        }
        using var ok = await Put(f.Port, link.Token, new ByteArrayContent([1]));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    [Fact]
    public async Task Upload_TooLarge_ByContentLength_Is413_NothingWritten()
    {
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link();
        using var r = await Put(f.Port, link.Token, new ByteArrayContent(new byte[UploadLinks.MaxUploadBytes + 1]));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, r.StatusCode);
        Assert.False(Directory.Exists(link.Folder));
        Assert.True(await WaitFor(() => f.Hub.GetEvents().Any(e => e.Summary == UploadsEndpoint.UploadFailedEvent)));
    }

    [Fact]
    public async Task Upload_TooLarge_Chunked_Is413_PartialFileRemoved()
    {
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link();
        HttpResponseMessage? r = null;
        try
        {
            r = await Put(f.Port, link.Token, new ChunkedContent(new byte[UploadLinks.MaxUploadBytes + 100_000]));
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, r.StatusCode);
        }
        catch (HttpRequestException)
        {
            // The server may answer and close before the client finished sending; that is a refusal too.
        }
        finally
        {
            r?.Dispose();
        }
        Assert.True(await WaitFor(() => !File.Exists(link.AttachAs) && !Directory.Exists(link.Folder)));
    }

    [Fact]
    public async Task Upload_Empty_Is400_NothingLeft()
    {
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link();
        using var r = await Put(f.Port, link.Token, new ByteArrayContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.False(Directory.Exists(link.Folder));
    }

    [Fact]
    public async Task Upload_FolderRefused_Is500()
    {
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link();
        // A file where the uploads folder should be: PathPolicy can't create the folder.
        File.WriteAllText(Path.Combine(env.Root, "uploads"), "x");
        using var r = await Put(f.Port, link.Token, new ByteArrayContent([1]));
        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
    }

    private static string? FindCurl()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            foreach (var name in new[] { "curl", "curl.exe" })
            {
                var p = Path.Combine(dir, name);
                if (File.Exists(p)) return p;
            }
        }
        return null;
    }

    /// <summary>The real curl client, as the upload_link command runs it: -fsS -T with a file big enough for
    /// Expect: 100-continue, then the 413 and 404 answers curl -f turns into exit code 22.</summary>
    [Fact]
    public async Task Upload_WithRealCurl()
    {
        var curl = FindCurl();
        Assert.SkipWhen(curl is null, "curl not on PATH");
        using var env = new UploadEnv();
        await using var f = await Started(uploads: env.Uploads);
        var link = env.Link("big file.bin");
        var src = Path.Combine(env.Root, "src.bin");
        var bytes = Pattern(3_000_000);
        await File.WriteAllBytesAsync(src, bytes, TestContext.Current.CancellationToken);

        async Task<(int Exit, string Out)> Run(string token)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(curl!) { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "-fsS", "-H", "Authorization: Bearer test-token-1", "-T", src, $"http://127.0.0.1:{f.Port}/uploads/{token}" })
                psi.ArgumentList.Add(a);
            using var p = System.Diagnostics.Process.Start(psi)!;
            var output = await p.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            await p.WaitForExitAsync(TestContext.Current.CancellationToken);
            return (p.ExitCode, output);
        }

        var (exit, stdout) = await Run(link.Token);
        Assert.Equal(0, exit);
        using (var json = JsonDocument.Parse(stdout))
            Assert.Equal(link.AttachAs, json.RootElement.GetProperty("attach_as").GetString());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(link.AttachAs, TestContext.Current.CancellationToken));

        Assert.Equal(22, (await Run(link.Token)).Exit);   // used: 404

        var big = Path.Combine(env.Root, "src.bin");
        await File.WriteAllBytesAsync(big, new byte[UploadLinks.MaxUploadBytes + 1], TestContext.Current.CancellationToken);
        var tooBig = env.Link("x.bin");
        Assert.NotEqual(0, (await Run(tooBig.Token)).Exit);   // 413 (22), or the connection closed early
        Assert.False(Directory.Exists(tooBig.Folder));
    }
}
