using System.Globalization;
using System.Text;
using ClippysRevenge.Core;

namespace ClippysRevenge.Core.Tests.Live;

/// <summary>
/// Prompt caching on the API path for real (SPEC 29.7, 29.10). Two calls with the same stable system part and
/// CachePrefixChars set; the second must report CacheRead > 0. Needs CLIPPY_LIVE=1, CLIPPY_LIVE_CLAUDE=1 and
/// ANTHROPIC_API_KEY in the test process. Skips cleanly without them. The key is never printed or logged.
/// </summary>
[Collection(LiveOutlookCollection.Name)]
[Trait("live", "claude")]
[Trait("os", "windows")]
public sealed class LiveClaudePromptCacheTests(LiveOutlook fx)
{
    private const string NoKey = "ANTHROPIC_API_KEY is not set (or not a valid key) in the test process; set it to run this live test.";

    /// <summary>Generic filler, roughly 25,000 characters (well over 5,000 tokens), above every model's minimum (SPEC 29.7).</summary>
    private static string StablePart()
    {
        var sb = new StringBuilder("You are a connectivity test with a long, constant instruction block. Answer only with JSON that matches the schema, with ok set to true.\n");
        for (var i = 1; i <= 220; i++)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"Rule {i}: when a message mentions item {i} of the quarterly planning review, treat the budget line, the owner and the delivery window as separate facts, and never merge them into one statement. ");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    [Fact(Timeout = 240_000)]
    public async Task Second_call_with_the_same_stable_system_part_reads_the_cache()
    {
        var model = LiveClaude.RequireEnabled();
        var ct = TestContext.Current.CancellationToken;
        var env = new EnvironmentApiKey(Environment.GetEnvironmentVariable, null, null);
        if (env.Read() is null) Assert.Skip(NoKey);

        using var api = new AnthropicApiModel(() => LiveClaude.Settings(model, DateTimeOffset.UtcNow), env.Read,
            origin: ApiKeyOrigin.Environment);

        var stable = StablePart();
        Assert.True(stable.Length > 20_000);

        async Task<ModelResult.Ok> CallAsync(string tail)
        {
            var request = new ModelRequest(stable + "\n\n" + tail, "ping", LiveClaude.OkSchema, model, LiveClaude.Effort,
                TimeSpan.FromSeconds(120), 256, CachePrefixChars: stable.Length);
            var result = await api.RunAsync(request, ct);
            if (result is ModelResult.RateLimited) Assert.Skip(LiveClaude.UsageLimit);
            if (result is ModelResult.Failed f)
                Assert.Fail($"The API call failed ({f.Kind}, code {f.Code?.ToString(CultureInfo.InvariantCulture) ?? "none"}).");
            return Assert.IsType<ModelResult.Ok>(result);
        }

        var first = await CallAsync("Call one.");
        await Task.Delay(TimeSpan.FromSeconds(4), ct);
        var second = await CallAsync("Call two.");

        Assert.NotNull(second.Usage);
        Assert.True(second.Usage!.CacheRead > 0,
            $"The second call reported no cache read (first: creation {first.Usage?.CacheCreation}, read {first.Usage?.CacheRead}; second: creation {second.Usage.CacheCreation}, read {second.Usage.CacheRead}).");
        fx.Result("claude-prompt-cache",
            $"first creation {first.Usage?.CacheCreation}, second cache_read {second.Usage.CacheRead}");
    }
}
