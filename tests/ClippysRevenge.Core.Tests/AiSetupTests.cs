using System.Reflection;
using System.Text.RegularExpressions;
using ClippysRevenge.Core;

namespace ClippysRevenge.Core.Tests;

public class AiSetupTests
{
    private const string V = "ANTHROPIC_API_KEY";
    private const string Mask = "sk-ant-…WXYZ";

    private static AiKeyState S(bool saved = false, bool unreadable = false, EnvKeyStatus env = EnvKeyStatus.NotSet,
        string? mask = null, bool same = false) => new(saved, unreadable, env, mask, same);

    [Fact]
    public void KeyPage_Row1_Unreadable()
    {
        var v = AiSetupFlow.KeyPage(S(saved: true, unreadable: true, env: EnvKeyStatus.Valid, mask: Mask));
        Assert.Equal("The saved key can't be read. Paste it again.", v.Message);
        Assert.True(v.ShowStoreEnvironmentKey);
        Assert.False(v.ShowUseSavedKey);
        Assert.Equal(AiSetupTexts.PasteDifferentLabel, v.KeyBoxLabel);
        Assert.Equal("", v.KeyBoxText);
        Assert.Equal(ApiKeyOrigin.Saved, v.CheckOrigin);
        Assert.True(v.NextEnabled);
    }

    [Fact]
    public void KeyPage_Row1_OrderBeatsEnvironment()
    {
        var v = AiSetupFlow.KeyPage(S(unreadable: true, env: EnvKeyStatus.Valid, mask: Mask));
        Assert.Equal("The saved key can't be read. Paste it again.", v.Message);
        Assert.True(v.ShowStoreEnvironmentKey);
        Assert.False(v.ShowUseSavedKey);
        Assert.Equal(ApiKeyOrigin.Environment, v.CheckOrigin);
        Assert.True(v.CheckEnabled);
        Assert.False(v.NextEnabled);
    }

    [Fact]
    public void KeyPage_Row2_SavedAndDifferentEnv()
    {
        var v = AiSetupFlow.KeyPage(S(saved: true, env: EnvKeyStatus.Valid, mask: Mask));
        Assert.Equal("A key is saved in Clippy. " + V + " on this PC holds a different key: sk-ant-…WXYZ.", v.Message);
        Assert.True(v.ShowStoreEnvironmentKey);
        Assert.True(v.ShowUseSavedKey);
        Assert.Equal(AiSetupTexts.PasteDifferentLabel, v.KeyBoxLabel);
        Assert.Equal("************", v.KeyBoxText);
        Assert.Equal(ApiKeyOrigin.Saved, v.CheckOrigin);
        Assert.True(v.CheckEnabled);
        Assert.True(v.NextEnabled);
    }

    [Fact]
    public void KeyPage_Row3_SavedSameEnv()
    {
        var v = AiSetupFlow.KeyPage(S(saved: true, env: EnvKeyStatus.Valid, mask: Mask, same: true));
        Assert.Equal("A key is saved in Clippy. It's the same key as " + V + ".", v.Message);
        Assert.False(v.ShowStoreEnvironmentKey);
        Assert.True(v.ShowUseSavedKey);
        Assert.Equal(AiSetupTexts.PasteDifferentLabel, v.KeyBoxLabel);
        Assert.Equal(ApiKeyOrigin.Saved, v.CheckOrigin);
        Assert.True(v.NextEnabled);
    }

    [Fact]
    public void KeyPage_Row4_SavedEnvInvalid()
    {
        var v = AiSetupFlow.KeyPage(S(saved: true, env: EnvKeyStatus.Invalid));
        Assert.Equal("A key is saved in Clippy. " + V + " is set, but it doesn't look like an API key, so Clippy ignores it.", v.Message);
        Assert.False(v.ShowStoreEnvironmentKey);
        Assert.True(v.ShowUseSavedKey);
        Assert.Equal(ApiKeyOrigin.Saved, v.CheckOrigin);
        Assert.True(v.NextEnabled);
    }

    [Fact]
    public void KeyPage_Row5_SavedOnly()
    {
        var v = AiSetupFlow.KeyPage(S(saved: true));
        Assert.Equal("A key is saved in Clippy.", v.Message);
        Assert.False(v.ShowStoreEnvironmentKey);
        Assert.True(v.ShowUseSavedKey);
        Assert.Equal(AiSetupTexts.PasteDifferentLabel, v.KeyBoxLabel);
        Assert.Equal(ApiKeyOrigin.Saved, v.CheckOrigin);
        Assert.True(v.NextEnabled);
    }

    [Fact]
    public void KeyPage_Row6_EnvValidOnly()
    {
        var v = AiSetupFlow.KeyPage(S(env: EnvKeyStatus.Valid, mask: Mask));
        Assert.Equal(V + " is set on this PC: " + Mask + ". Store this key in Clippy, or paste a different key.", v.Message);
        Assert.True(v.ShowStoreEnvironmentKey);
        Assert.False(v.ShowUseSavedKey);
        Assert.Equal(AiSetupTexts.PasteDifferentLabel, v.KeyBoxLabel);
        Assert.Equal("", v.KeyBoxText);
        Assert.Equal(ApiKeyOrigin.Environment, v.CheckOrigin);
        Assert.True(v.CheckEnabled);
        Assert.False(v.NextEnabled);
    }

    [Fact]
    public void KeyPage_Row7_EnvInvalidOnly()
    {
        var v = AiSetupFlow.KeyPage(S(env: EnvKeyStatus.Invalid));
        Assert.Equal(V + " is set, but it doesn't look like an API key, so Clippy ignores it. Paste your Anthropic API key, or use Claude Code instead.", v.Message);
        Assert.False(v.ShowStoreEnvironmentKey);
        Assert.False(v.ShowUseSavedKey);
        Assert.Equal(AiSetupTexts.PasteLabel, v.KeyBoxLabel);
        Assert.Null(v.CheckOrigin);
        Assert.False(v.CheckEnabled);
        Assert.False(v.NextEnabled);
    }

    [Fact]
    public void KeyPage_Row8_Nothing()
    {
        var v = AiSetupFlow.KeyPage(AiKeyState.None);
        Assert.Equal("Paste your Anthropic API key, or use Claude Code instead.", v.Message);
        Assert.False(v.ShowStoreEnvironmentKey);
        Assert.False(v.ShowUseSavedKey);
        Assert.Equal(AiSetupTexts.PasteLabel, v.KeyBoxLabel);
        Assert.Equal("", v.KeyBoxText);
        Assert.Null(v.CheckOrigin);
        Assert.False(v.CheckEnabled);
        Assert.False(v.NextEnabled);
    }

    [Fact]
    public void KeyPage_NullThrows() => Assert.Throws<ArgumentNullException>(() => AiSetupFlow.KeyPage(null!));

    [Fact]
    public void ClaudePage_Cases()
    {
        var nf = AiSetupFlow.ClaudePage(false, new ModelStatus(true, "ready"));
        Assert.Equal(AiSetupTexts.NotInstalled, nf.StatusText);
        Assert.False(nf.StatusReady);
        Assert.True(nf.ShowInstall);
        Assert.False(nf.ShowSignIn);
        Assert.Equal(AiSetupTexts.InstallNote, nf.Note);
        Assert.True(nf.ShowCommand);

        var run = AiSetupFlow.ClaudePage(true, null);
        Assert.Equal(AiTabTexts.Checking, run.StatusText);
        Assert.False(run.StatusReady || run.ShowInstall || run.ShowSignIn || run.ShowCommand);
        Assert.Null(run.Note);

        var ok = AiSetupFlow.ClaudePage(true, new ModelStatus(true, "Signed in"));
        Assert.Equal("Signed in", ok.StatusText);
        Assert.True(ok.StatusReady);
        Assert.False(ok.ShowInstall || ok.ShowSignIn || ok.ShowCommand);
        Assert.Null(ok.Note);

        var no = AiSetupFlow.ClaudePage(true, new ModelStatus(false, "Not signed in"));
        Assert.Equal("Not signed in", no.StatusText);
        Assert.False(no.StatusReady);
        Assert.True(no.ShowSignIn);
        Assert.False(no.ShowInstall || no.ShowCommand);
        Assert.Equal(AiSetupTexts.SignInNote, no.Note);
    }

    [Fact]
    public void InstallNote_Exact() =>
        Assert.Equal("This opens a PowerShell window that runs Anthropic's installer: irm https://claude.ai/install.ps1 | iex. When it's done, press Re-check.",
            AiSetupTexts.InstallNote);

    [Theory]
    [InlineData(AiSource.SavedKey, "Clippy will use the API key saved in Clippy.")]
    [InlineData(AiSource.EnvironmentKey, "Clippy will use the API key from " + V + ".")]
    [InlineData(AiSource.None, "No API key is set up yet.")]
    [InlineData((AiSource)42, "No API key is set up yet.")]
    public void DoneText_Sources(AiSource source, string first)
    {
        Assert.Equal(first + "\r\nAI drafts are on.\r\nYou can open this window again from the tray: AI drafts → Set up AI…",
            AiSetupFlow.DoneText(source, false, true));
        Assert.Equal(first + "\r\nAI drafts stay off until you turn them on.\r\nYou can open this window again from the tray: AI drafts → Set up AI…",
            AiSetupFlow.DoneText(source, false, false));
    }

    [Fact]
    public void DoneText_ClaudeCode()
    {
        Assert.StartsWith("Clippy will use Claude Code on this PC.\r\n", AiSetupFlow.DoneText(AiSource.ClaudeCode, true, true));
        Assert.StartsWith("Clippy will use Claude Code once it's installed and signed in.\r\nAI drafts stay off",
            AiSetupFlow.DoneText(AiSource.ClaudeCode, false, false));
    }

    [Fact]
    public void EnvLine_Cases()
    {
        Assert.Equal(V + ": " + Mask + " (the same key is saved)", AiSetupTexts.EnvLine(S(saved: true, env: EnvKeyStatus.Valid, mask: Mask, same: true)));
        Assert.Equal(V + ": " + Mask, AiSetupTexts.EnvLine(S(saved: true, env: EnvKeyStatus.Valid, mask: Mask)));
        Assert.Equal(V + " is set, but it doesn't look like an API key, so Clippy ignores it.", AiSetupTexts.EnvLine(S(env: EnvKeyStatus.Invalid)));
        Assert.Equal(V + " isn't set.", AiSetupTexts.EnvLine(AiKeyState.None));
        Assert.Throws<ArgumentNullException>(() => AiSetupTexts.EnvLine(null!));
    }

    [Fact]
    public void TabAndMenuTexts_Exact()
    {
        Assert.Equal("Automatic: the saved API key, else ANTHROPIC_API_KEY, else Claude Code", AiTabTexts.UseAuto);
        Assert.Equal("Clippy uses ANTHROPIC_API_KEY because no key is saved in Clippy. Fix the variable and restart Clippy, save a different key, or choose Claude Code.", AiTabTexts.EnvKeyHint);
        Assert.Equal("Set up AI…", AiMenuTexts.Setup);
        Assert.Equal("ANTHROPIC_API_KEY isn't set any more.", AiSetupTexts.EnvGone);
    }

    [Fact]
    public void SetupTexts_NoSignInWords()
    {
        var texts = typeof(AiSetupTexts).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string)).Select(f => (f.Name, (string)f.GetValue(null)!))
            .Concat(typeof(AiSetupTexts).GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(p => p.PropertyType == typeof(string)).Select(p => (p.Name, (string)p.GetValue(null)!)))
            .ToList();
        Assert.NotEmpty(texts);
        foreach (var (name, text) in texts)
        {
            Assert.False(string.IsNullOrEmpty(text), name);
            Assert.DoesNotMatch(@"(?i)login|oauth|setup-token", text);
            if (name is not ("InstallCommand" or "InstallNote"))
                Assert.DoesNotContain("claude.ai", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ForbiddenRegex_CatchesLoginLiteral() =>
        Assert.Matches(@"(?i)claude\.ai|\blogin\b|/login|setup-token|oauth", "https://claude.ai/login");
}
