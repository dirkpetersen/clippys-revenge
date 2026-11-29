using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace ClippysRevenge.Core.Tests;

public class ApiKeySourcesTests
{
    private const string K1 = "sk-ant-api03-abcdefgh", K2 = "sk-ant-api03-zzzzzzzz";

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add(logLevel + "|" + formatter(state, exception));
    }

    private static EnvironmentApiKey Env(string? process, string? user, ILogger? logger = null) =>
        new(_ => process, _ => user, logger);

    [Theory]
    [InlineData(AiBackend.Auto, true, true, AiSource.SavedKey)]
    [InlineData(AiBackend.Auto, true, false, AiSource.SavedKey)]
    [InlineData(AiBackend.Auto, false, true, AiSource.EnvironmentKey)]
    [InlineData(AiBackend.Auto, false, false, AiSource.ClaudeCode)]
    [InlineData(AiBackend.ApiKey, true, true, AiSource.SavedKey)]
    [InlineData(AiBackend.ApiKey, true, false, AiSource.SavedKey)]
    [InlineData(AiBackend.ApiKey, false, true, AiSource.EnvironmentKey)]
    [InlineData(AiBackend.ApiKey, false, false, AiSource.None)]
    [InlineData(AiBackend.ClaudeCode, true, true, AiSource.ClaudeCode)]
    [InlineData(AiBackend.ClaudeCode, true, false, AiSource.ClaudeCode)]
    [InlineData(AiBackend.ClaudeCode, false, true, AiSource.ClaudeCode)]
    [InlineData(AiBackend.ClaudeCode, false, false, AiSource.ClaudeCode)]
    [InlineData((AiBackend)99, false, true, AiSource.EnvironmentKey)]
    [InlineData((AiBackend)99, false, false, AiSource.ClaudeCode)]
    public void Choose(AiBackend b, bool saved, bool env, AiSource expected) =>
        Assert.Equal(expected, AiSourceChooser.Choose(b, saved, env));

    [Fact]
    public void Env_trims_and_records_LastValid()
    {
        var e = Env(" " + K1 + " ", null);
        Assert.Null(e.LastValid);
        Assert.Equal(EnvKeyStatus.Valid, e.Status());
        Assert.Equal(K1, e.Read());
        Assert.Equal(K1, e.LastValid);
    }

    [Fact]
    public void Env_falls_back_to_user()
    {
        Assert.Equal(K2, Env(null, K2).Read());
        Assert.Equal(EnvKeyStatus.Valid, Env("   ", K2).Status());
    }

    [Fact]
    public void Env_invalid_process_value_is_not_skipped()
    {
        int userCalls = 0;
        var e = new EnvironmentApiKey(_ => "has space inside", _ => { userCalls++; return K2; });
        Assert.Equal(EnvKeyStatus.Invalid, e.Status());
        Assert.Null(e.Read());
        Assert.Equal(0, userCalls);
    }

    [Fact]
    public void Env_throwing_lookups()
    {
        var e = new EnvironmentApiKey(_ => throw new InvalidOperationException(), _ => K2);
        Assert.Equal(EnvKeyStatus.Valid, e.Status());
        var both = new EnvironmentApiKey(_ => throw new InvalidOperationException(), _ => throw new InvalidOperationException());
        Assert.Equal(EnvKeyStatus.NotSet, both.Status());
        Assert.Equal(EnvKeyStatus.NotSet, new EnvironmentApiKey(_ => null, null).Status());
        Assert.Null(both.Read());
    }

    [Fact]
    public void Env_all_asterisks_invalid() =>
        Assert.Equal(EnvKeyStatus.Invalid, Env("************", null).Status());

    [Fact]
    public void Env_invalid_warns_once_without_the_value()
    {
        var log = new CapturingLogger();
        var e = Env("bad value here", null, log);
        e.Status();
        e.Read();
        var line = Assert.Single(log.Lines);
        Assert.Equal("Warning|" + EnvironmentApiKey.InvalidWarning, line);
        Assert.DoesNotContain("bad value", line);
    }

    [Fact]
    public void Env_reads_every_call()
    {
        int n = 0;
        var e = new EnvironmentApiKey(_ => { n++; return K1; }, null);
        e.Read(); e.Read(); e.Read();
        Assert.Equal(3, n);
    }

    [Fact]
    public void Env_null_process_func_throws() =>
        Assert.Throws<ArgumentNullException>(() => new EnvironmentApiKey(null!, null));

    [Theory]
    [InlineData("sk-ant-api03-abcdWXYZ", "sk-ant-…WXYZ")]
    [InlineData("sk-ant-1234567", "…4567")]
    [InlineData("abcdefghijkl", "…ijkl")]
    [InlineData("abcdefghijk", "…")]
    [InlineData(null, "…")]
    [InlineData("   ", "…")]
    [InlineData("  sk-ant-api03-abcdWXYZ  ", "sk-ant-…WXYZ")]
    public void Mask(string? key, string expected) => Assert.Equal(expected, ApiKeyMask.Mask(key));

    [Theory]
    [InlineData("", true, ApiKeyFieldAction.Nothing)]
    [InlineData("  ", false, ApiKeyFieldAction.Nothing)]
    [InlineData(ApiKeyField.Placeholder, true, ApiKeyFieldAction.Keep)]
    [InlineData(ApiKeyField.Placeholder, false, ApiKeyFieldAction.Nothing)]
    [InlineData("*****", true, ApiKeyFieldAction.Keep)]
    [InlineData("sk-ant-x", true, ApiKeyFieldAction.Save)]
    [InlineData("*a*", false, ApiKeyFieldAction.Nothing)]
    [InlineData("*a*", true, ApiKeyFieldAction.Keep)]
    [InlineData("************sk-ant-x…", true, ApiKeyFieldAction.Keep)]
    [InlineData("************sk-ant-x…", false, ApiKeyFieldAction.Nothing)]
    [InlineData("sk-ant-ab*cd", true, ApiKeyFieldAction.Keep)]
    [InlineData(null, true, ApiKeyFieldAction.Nothing)]
    public void Decide(string? text, bool saved, ApiKeyFieldAction expected) =>
        Assert.Equal(expected, ApiKeyField.Decide(text, saved));

    [Fact]
    public void Field_placeholder()
    {
        Assert.Equal(12, ApiKeyField.Placeholder.Length);
        Assert.All(ApiKeyField.Placeholder, c => Assert.Equal('*', c));
        Assert.Equal(ApiKeyField.Placeholder, ApiKeyField.TextFor(true));
        Assert.Equal("", ApiKeyField.TextFor(false));
    }

    [Fact]
    public void KeyStates()
    {
        var same = AiKeyStates.Read(() => K1, Env(K1, null));
        Assert.Equal(new AiKeyState(true, false, EnvKeyStatus.Valid, ApiKeyMask.Mask(K1), true), same);

        Assert.False(AiKeyStates.Read(() => K1, Env(K2, null)).EnvMatchesSaved);

        var io = AiKeyStates.Read(() => throw new IOException(), Env(null, null));
        Assert.True(io.SavedUnreadable);
        Assert.False(io.KeySaved);
        var crypto = AiKeyStates.Read(() => throw new CryptographicException(), Env(null, null));
        Assert.True(crypto.SavedUnreadable);
        Assert.False(crypto.KeySaved);

        var bad = AiKeyStates.Read(() => "bad key", Env(null, null));
        Assert.False(bad.KeySaved);
        Assert.False(bad.SavedUnreadable);

        var invalidEnv = AiKeyStates.Read(() => null, Env("not valid", null));
        Assert.Equal(EnvKeyStatus.Invalid, invalidEnv.Env);
        Assert.Null(invalidEnv.EnvMask);

        Assert.Equal(AiKeyState.None, AiKeyStates.Read(() => null, Env(null, null)));
    }

    [Fact]
    public void Texts()
    {
        Assert.Equal("Uses the saved API key", AiSourceTexts.MenuLine(AiSource.SavedKey));
        Assert.Equal("Uses the API key from ANTHROPIC_API_KEY", AiSourceTexts.MenuLine(AiSource.EnvironmentKey));
        Assert.Equal("Uses Claude Code", AiSourceTexts.MenuLine(AiSource.ClaudeCode));
        Assert.Equal("", AiSourceTexts.MenuLine(AiSource.None));
        Assert.Equal("AI drafts now use the saved API key", AiSourceTexts.Event(AiSource.SavedKey));
        Assert.Equal("AI drafts now use the API key from ANTHROPIC_API_KEY", AiSourceTexts.Event(AiSource.EnvironmentKey));
        Assert.Equal("AI drafts now use Claude Code", AiSourceTexts.Event(AiSource.ClaudeCode));
        Assert.Equal("", AiSourceTexts.Event(AiSource.None));
    }
}
