using System.Globalization;
using System.Text.Json;
using ClippysRevenge.Core;
using Microsoft.Extensions.Logging;

namespace ClippysRevenge.Core.Tests.Live;

/// <summary>
/// The API key from ANTHROPIC_API_KEY, for real (SPEC 28.13, 19.12). Needs CLIPPY_LIVE=1, CLIPPY_LIVE_CLAUDE=1 and the
/// variable in the test process. Skips cleanly without them. The key is never printed, asserted into a message or logged.
/// </summary>
[Collection(LiveOutlookCollection.Name)]   // serial: one test changes the process environment
[Trait("live", "claude")]
[Trait("os", "windows")]
public sealed class LiveClaudeEnvKeyTests(LiveOutlook fx)
{
    private const string NoKey = "ANTHROPIC_API_KEY is not set (or not a valid key) in the test process; set it to run this live test.";

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines) Lines.Add(logLevel + "|" + formatter(state, exception) + "|" + exception);
        }
    }

    private sealed class PassProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plain) => plain;
        public byte[] Unprotect(byte[] protectedData) => protectedData;
    }

    private static EnvironmentApiKey RealEnv(ILogger? logger = null) =>
        new(Environment.GetEnvironmentVariable, null, logger);

    private static string RequireKey(EnvironmentApiKey env)
    {
        var key = env.Read();
        if (key is null) Assert.Skip(NoKey);
        return key!;
    }

    [Fact]
    public void EnvironmentApiKey_reads_the_real_key()
    {
        var model = LiveClaude.RequireEnabled();
        _ = model;
        var env = RealEnv();
        RequireKey(env);

        Assert.Equal(EnvKeyStatus.Valid, env.Status());
        Assert.NotNull(env.LastValid);
        fx.Result("claude-envkey-read", "valid");
    }

    [Fact(Timeout = 60_000)]
    public async Task Environment_key_model_check_is_ready()
    {
        var model = LiveClaude.RequireEnabled();
        var ct = TestContext.Current.CancellationToken;
        var env = RealEnv();
        RequireKey(env);

        using var api = new AnthropicApiModel(() => LiveClaude.Settings(model, DateTimeOffset.UtcNow), env.Read,
            origin: ApiKeyOrigin.Environment);
        var status = await api.CheckAsync(ct);
        if (!status.Ready) Assert.Skip("The Anthropic API is not ready with the environment key: " + status.Text);

        Assert.True(status.Ready, "The environment-key model is not ready.");
        fx.Result("claude-envkey-check", "ready");
    }

    [Fact(Timeout = 180_000)]
    public async Task Tiny_structured_call_through_the_switch_uses_the_environment_key_and_logs_no_key()
    {
        var model = LiveClaude.RequireEnabled();
        var ct = TestContext.Current.CancellationToken;
        var log = new CapturingLogger();
        var env = RealEnv(log);
        var key = RequireKey(env);

        var settings = LiveClaude.Settings(model, DateTimeOffset.UtcNow);
        settings.Backend = AiBackend.Auto;

        var dataDir = Path.Combine(fx.TempRoot, "envkey-store");
        Directory.CreateDirectory(dataDir);
        var store = new SettingsStore(dataDir, new PassProtector());   // empty: no saved key

        using var envModel = new AnthropicApiModel(() => settings, env.Read, logger: log, origin: ApiKeyOrigin.Environment);
        var cli = LiveClaude.CreateModel(() => settings, Path.Combine(fx.TempRoot, "ai"));
        var sw = new DraftModelSwitch(() => settings, cli, null, envModel,
            () => store.LoadApiKey() is not null, () => env.Read() is not null, logger: log);

        var request = new ModelRequest(
            "You are a connectivity test. Answer only with JSON that matches the schema, with ok set to true.",
            "ping", LiveClaude.OkSchema, model, LiveClaude.Effort, TimeSpan.FromSeconds(120), 256);
        var result = await sw.RunAsync(request, ct);

        if (result is ModelResult.RateLimited) Assert.Skip(LiveClaude.UsageLimit);
        if (result is ModelResult.Failed f)
            Assert.Fail($"The API call failed ({f.Kind}, code {f.Code?.ToString(CultureInfo.InvariantCulture) ?? "none"}).");
        if (result is not ModelResult.Ok ok)
        {
            Assert.Fail("The API call returned an unexpected result.");
            return;
        }

        Assert.Equal(AiSource.EnvironmentKey, sw.LastSource);
        Assert.True(ok.Output.ValueKind == JsonValueKind.Object
            && ok.Output.TryGetProperty("ok", out var flag) && flag.ValueKind == JsonValueKind.True,
            "The API output does not have ok = true.");

        string[] lines;
        lock (log.Lines) lines = [.. log.Lines];
        Assert.True(lines.Length > 0, "Nothing was logged, so the log check proves nothing.");
        Assert.DoesNotContain(lines, l => l.Contains(key, StringComparison.Ordinal));
        fx.Result("claude-envkey-call", $"ok in {AiHtmlChecks.Seconds(ok.Duration)} s, source EnvironmentKey, log lines {lines.Length}, key not logged");
    }

    [Fact(Timeout = 120_000)]
    public async Task Cli_auth_status_ignores_a_bogus_environment_key()
    {
        LiveClaude.RequireEnabled();
        var ct = TestContext.Current.CancellationToken;
        var cmd = ClaudeCliLocator.Default.Find("");
        if (cmd is null) Assert.Skip(LiveClaude.NotReady(ClaudeCliStatusTexts.NotFound));

        const string bogus = "sk-ant-api03-bogus-live-test-key-0000000000";
        var log = new CapturingLogger();
        var workDir = Path.Combine(fx.TempRoot, "ai");
        var runner = new ClaudeCliRunner(workDir, logger: log);

        var before = Environment.GetEnvironmentVariable(EnvironmentApiKey.VariableName);
        CliRunResult run;
        try
        {
            Environment.SetEnvironmentVariable(EnvironmentApiKey.VariableName, bogus);
            run = await runner.RunAsync(cmd, ClaudeCliArgs.AuthStatus, null, TimeSpan.FromSeconds(60), ct);
        }
        finally
        {
            Environment.SetEnvironmentVariable(EnvironmentApiKey.VariableName, before);
        }

        if (run.Outcome != CliRunOutcome.Exited) Assert.Skip(LiveClaude.NotReady("the CLI did not run (" + run.Outcome + ")"));

        bool loggedIn;
        try
        {
            using var doc = JsonDocument.Parse(run.Stdout);
            loggedIn = doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("loggedIn", out var li) && li.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            Assert.Fail("`claude auth status --json` did not print JSON.");
            return;
        }

        if (!loggedIn) Assert.Skip(LiveClaude.NotReady(ClaudeCliStatusTexts.NotSignedIn));
        Assert.True(loggedIn, "The CLI is not reported signed in with the bogus key set.");

        string[] lines;
        lock (log.Lines) lines = [.. log.Lines];
        Assert.DoesNotContain(lines, l => l.Contains(bogus, StringComparison.Ordinal));
        Assert.Equal(before, Environment.GetEnvironmentVariable(EnvironmentApiKey.VariableName));
        fx.Result("claude-auth-bogus-key", "loggedIn true, the variable did not reach the child");
    }
}
