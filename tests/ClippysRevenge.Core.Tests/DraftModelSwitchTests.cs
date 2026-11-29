using Microsoft.Extensions.Logging;

namespace ClippysRevenge.Core.Tests;

public class DraftModelSwitchTests
{
    private sealed class Tagged(string tag, ModelResult? result = null) : IDraftModel
    {
        public int Checks;
        public int Runs;

        public Task<ModelStatus> CheckAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref Checks);
            return Task.FromResult(new ModelStatus(true, tag));
        }

        public Task<ModelResult> RunAsync(ModelRequest request, CancellationToken ct)
        {
            Interlocked.Increment(ref Runs);
            return Task.FromResult(result ?? new ModelResult.Failed(ModelFailure.BadInput, tag switch
            {
                "cli" => 1,
                "saved" => 2,
                _ => 3,
            }));
        }
    }

    private static readonly ModelRequest Req = new("s", "u", "{}", "m", "low", TimeSpan.FromSeconds(1), 1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Rig
    {
        public AiDraftingSettings Settings { get; } = new();
        public Tagged Cli { get; }
        public Tagged Saved { get; }
        public Tagged Env { get; }
        public bool HasSaved;
        public bool HasEnv;
        public List<AiSource> Changes { get; } = [];
        public CapturingLog Log { get; } = new();
        public DraftModelSwitch Switch { get; }

        public Rig(ModelResult? savedResult = null, Action<AiSource>? onChange = null)
        {
            Cli = new Tagged("cli");
            Saved = new Tagged("saved", savedResult);
            Env = new Tagged("env");
            Switch = new DraftModelSwitch(() => Settings, Cli, Saved, Env, () => HasSaved, () => HasEnv,
                s => { Changes.Add(s); onChange?.Invoke(s); }, Log);
        }
    }

    [Fact]
    public async Task Auto_with_saved_key_uses_the_saved_model()
    {
        var r = new Rig { HasSaved = true, HasEnv = true };
        Assert.Equal("saved", (await r.Switch.CheckAsync(Ct)).Text);
        Assert.Equal(2, ((ModelResult.Failed)await r.Switch.RunAsync(Req, Ct)).Code);
        Assert.Equal((1, 1), (r.Saved.Checks, r.Saved.Runs));
        Assert.Equal(0, r.Env.Checks + r.Env.Runs + r.Cli.Checks + r.Cli.Runs);
    }

    [Fact]
    public async Task Auto_without_saved_key_uses_the_environment_model()
    {
        var r = new Rig { HasEnv = true };
        Assert.Equal("env", (await r.Switch.CheckAsync(Ct)).Text);
        Assert.Equal(3, ((ModelResult.Failed)await r.Switch.RunAsync(Req, Ct)).Code);
        Assert.Equal(0, r.Saved.Checks + r.Saved.Runs + r.Cli.Checks + r.Cli.Runs);
    }

    [Fact]
    public async Task Auto_without_keys_uses_the_cli()
    {
        var r = new Rig();
        Assert.Equal("cli", (await r.Switch.CheckAsync(Ct)).Text);
        Assert.Equal(1, ((ModelResult.Failed)await r.Switch.RunAsync(Req, Ct)).Code);
        Assert.Equal(0, r.Saved.Checks + r.Saved.Runs + r.Env.Checks + r.Env.Runs);
    }

    [Fact]
    public async Task ApiKey_without_keys_gives_no_source_and_calls_nothing()
    {
        var r = new Rig();
        r.Settings.Backend = AiBackend.ApiKey;
        Assert.Equal(new ModelStatus(false, "✗ No API key saved and ANTHROPIC_API_KEY isn't set."), await r.Switch.CheckAsync(Ct));
        Assert.IsType<ModelResult.NotSignedIn>(await r.Switch.RunAsync(Req, Ct));
        Assert.Equal(0, r.Saved.Checks + r.Saved.Runs + r.Env.Checks + r.Env.Runs + r.Cli.Checks + r.Cli.Runs);
        Assert.Null(r.Switch.LastSource);
        Assert.Empty(r.Changes);
    }

    [Fact]
    public async Task ClaudeCode_backend_ignores_keys()
    {
        var r = new Rig { HasSaved = true, HasEnv = true };
        r.Settings.Backend = AiBackend.ClaudeCode;
        Assert.Equal("cli", (await r.Switch.CheckAsync(Ct)).Text);
        await r.Switch.RunAsync(Req, Ct);
        Assert.Equal(0, r.Saved.Checks + r.Saved.Runs + r.Env.Checks + r.Env.Runs);
    }

    public static TheoryData<ModelResult> Failures => new()
    {
        new ModelResult.NotSignedIn(),
        new ModelResult.RateLimited(null),
        new ModelResult.Failed(ModelFailure.Http, 500),
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_failure_of_the_chosen_source_is_the_result_with_no_fall_through(ModelResult failure)
    {
        var r = new Rig(failure) { HasSaved = true, HasEnv = true };
        var result = await r.Switch.RunAsync(Req, Ct);
        Assert.Same(failure, result);
        Assert.Equal(0, r.Cli.Runs + r.Env.Runs);
    }

    [Fact]
    public async Task The_source_is_decided_per_call()
    {
        var r = new Rig { HasSaved = true, HasEnv = true };
        Assert.Equal("saved", (await r.Switch.CheckAsync(Ct)).Text);
        r.HasSaved = false;
        Assert.Equal("env", (await r.Switch.CheckAsync(Ct)).Text);
    }

    [Fact]
    public async Task A_chosen_source_without_a_model_is_unavailable()
    {
        var sw = new DraftModelSwitch(() => new AiDraftingSettings(), new Tagged("cli"), null, null, () => true, () => false);
        Assert.Equal(new ModelStatus(false, DraftModelSwitch.ApiKeyUnavailableText), await sw.CheckAsync(Ct));
        Assert.Equal(new ModelResult.Failed(ModelFailure.NotInstalled, null), await sw.RunAsync(Req, Ct));
        var env = new DraftModelSwitch(() => new AiDraftingSettings(), new Tagged("cli"), null, null, () => false, () => true);
        Assert.Equal(new ModelStatus(false, DraftModelSwitch.ApiKeyUnavailableText), await env.CheckAsync(Ct));
        Assert.Equal(new ModelResult.Failed(ModelFailure.NotInstalled, null), await env.RunAsync(Req, Ct));
    }

    [Fact]
    public async Task SourceChanged_fires_only_for_runs_that_change_the_source()
    {
        var r = new Rig { HasSaved = true };
        await r.Switch.CheckAsync(Ct);
        Assert.Empty(r.Changes);
        await r.Switch.RunAsync(Req, Ct);
        await r.Switch.RunAsync(Req, Ct);
        r.HasSaved = false;
        await r.Switch.RunAsync(Req, Ct);
        Assert.Equal([AiSource.SavedKey, AiSource.ClaudeCode], r.Changes);
        Assert.Equal(["AI drafts: using SavedKey.", "AI drafts: using ClaudeCode."], r.Log.Lines);
    }

    [Fact]
    public async Task LastSource_follows_checks_and_runs_but_not_None()
    {
        var r = new Rig { HasEnv = true };
        Assert.Null(r.Switch.LastSource);
        await r.Switch.CheckAsync(Ct);
        Assert.Equal(AiSource.EnvironmentKey, r.Switch.LastSource);
        r.HasEnv = false;
        r.Settings.Backend = AiBackend.ApiKey;
        await r.Switch.CheckAsync(Ct);
        Assert.Equal(AiSource.EnvironmentKey, r.Switch.LastSource);
    }

    [Fact]
    public async Task Throwing_probes_count_as_false_and_a_throwing_settings_gives_the_cli()
    {
        var cli = new Tagged("cli");
        var env = new Tagged("env");
        var log = new CapturingLog();
        var sw = new DraftModelSwitch(() => new AiDraftingSettings(), cli, new Tagged("saved"), env,
            () => throw new InvalidOperationException("SECRET"), () => true, logger: log);
        Assert.Equal("env", (await sw.CheckAsync(Ct)).Text);
        Assert.DoesNotContain(log.Lines, l => l.Contains("SECRET", StringComparison.Ordinal));
        Assert.Contains(log.Lines, l => l.Contains("InvalidOperationException", StringComparison.Ordinal));

        var sw2 = new DraftModelSwitch(() => throw new InvalidOperationException("x"), cli, new Tagged("saved"), env,
            () => true, () => true);
        Assert.Equal(AiSource.ClaudeCode, sw2.ChooseSource());
        Assert.Equal("cli", (await sw2.CheckAsync(Ct)).Text);
    }

    [Fact]
    public async Task A_throwing_sourceChanged_does_not_change_the_result()
    {
        var r = new Rig(onChange: _ => throw new InvalidOperationException("x")) { HasSaved = true };
        Assert.Equal(2, ((ModelResult.Failed)await r.Switch.RunAsync(Req, Ct)).Code);
    }

    [Fact]
    public async Task Argument_checks()
    {
        var cli = new Tagged("cli");
        var s = new AiDraftingSettings();
        Assert.Throws<ArgumentNullException>(() => new DraftModelSwitch(null!, cli, null, null, () => false, () => false));
        Assert.Throws<ArgumentNullException>(() => new DraftModelSwitch(() => s, null!, null, null, () => false, () => false));
        Assert.Throws<ArgumentNullException>(() => new DraftModelSwitch(() => s, cli, null, null, null!, () => false));
        Assert.Throws<ArgumentNullException>(() => new DraftModelSwitch(() => s, cli, null, null, () => false, null!));
        var sw = new DraftModelSwitch(() => s, cli, null, null, () => false, () => false);
        await Assert.ThrowsAsync<ArgumentNullException>(() => sw.RunAsync(null!, Ct));
    }

    [Fact]
    public async Task Concurrent_runs_with_alternating_sources_are_safe()
    {
        var calls = 0;
        var flip = 0;
        var cli = new Tagged("cli");
        var saved = new Tagged("saved");
        var sw = new DraftModelSwitch(() => new AiDraftingSettings(), cli, saved, null,
            () => (Interlocked.Increment(ref flip) & 1) == 0, () => false, _ => Interlocked.Increment(ref calls));
        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => sw.RunAsync(Req, Ct), Ct)));
        Assert.InRange(calls, 1, 50);
        Assert.Equal(50, cli.Runs + saved.Runs);
    }
}
