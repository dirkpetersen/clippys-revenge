namespace ClippysRevenge.Core;

public enum AiSetupPage { ApiKey, ClaudeCode, Done }

/// <summary>Page 1 (SPEC 28.8).</summary>
public sealed record AiKeyPageView(string Message, bool ShowStoreEnvironmentKey, bool ShowUseSavedKey,
    string KeyBoxLabel, bool CheckEnabled, ApiKeyOrigin? CheckOrigin, bool NextEnabled, string KeyBoxText);

/// <summary>Page 2 (SPEC 28.8).</summary>
public sealed record AiClaudePageView(string StatusText, bool StatusReady, bool ShowInstall, bool ShowSignIn,
    string? Note, bool ShowCommand);

public static class AiSetupFlow
{
    private static string V => EnvironmentApiKey.VariableName;

    /// <exception cref="ArgumentNullException">state is null.</exception>
    public static AiKeyPageView KeyPage(AiKeyState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var s = state;
        string message;
        bool store, use;
        var envValid = s.Env == EnvKeyStatus.Valid;
        if (s.SavedUnreadable)
        {
            message = "The saved key can't be read. Paste it again.";
            store = envValid; use = false;
        }
        else if (s.KeySaved && envValid && !s.EnvMatchesSaved)
        {
            message = "A key is saved in Clippy. " + V + " on this PC holds a different key: " + s.EnvMask + ".";
            store = true; use = true;
        }
        else if (s.KeySaved && envValid)
        {
            message = "A key is saved in Clippy. It's the same key as " + V + ".";
            store = false; use = true;
        }
        else if (s.KeySaved && s.Env == EnvKeyStatus.Invalid)
        {
            message = "A key is saved in Clippy. " + V + " is set, but it doesn't look like an API key, so Clippy ignores it.";
            store = false; use = true;
        }
        else if (s.KeySaved)
        {
            message = "A key is saved in Clippy.";
            store = false; use = true;
        }
        else if (envValid)
        {
            message = V + " is set on this PC: " + s.EnvMask + ". Store this key in Clippy, or paste a different key.";
            store = true; use = false;
        }
        else if (s.Env == EnvKeyStatus.Invalid)
        {
            message = V + " is set, but it doesn't look like an API key, so Clippy ignores it. Paste your Anthropic API key, or use Claude Code instead.";
            store = false; use = false;
        }
        else
        {
            message = "Paste your Anthropic API key, or use Claude Code instead.";
            store = false; use = false;
        }

        ApiKeyOrigin? origin = s.KeySaved ? ApiKeyOrigin.Saved : envValid ? ApiKeyOrigin.Environment : null;
        return new AiKeyPageView(message, store, use,
            store || use ? AiSetupTexts.PasteDifferentLabel : AiSetupTexts.PasteLabel,
            origin is not null, origin, s.KeySaved,
            s.SavedUnreadable ? "" : ApiKeyField.TextFor(s.KeySaved));
    }

    /// <summary>status null = a check is running (when found).</summary>
    public static AiClaudePageView ClaudePage(bool found, ModelStatus? status)
    {
        if (!found)
            return new AiClaudePageView(AiSetupTexts.NotInstalled, false, true, false, AiSetupTexts.InstallNote, true);
        if (status is null)
            return new AiClaudePageView(AiTabTexts.Checking, false, false, false, null, false);
        return status.Ready
            ? new AiClaudePageView(status.Text, true, false, false, null, false)
            : new AiClaudePageView(status.Text, false, false, true, AiSetupTexts.SignInNote, false);
    }

    public static string DoneText(AiSource source, bool claudeReady, bool draftsOn)
    {
        var first = source switch
        {
            AiSource.SavedKey => "Clippy will use the API key saved in Clippy.",
            AiSource.EnvironmentKey => "Clippy will use the API key from " + V + ".",
            AiSource.ClaudeCode when claudeReady => "Clippy will use Claude Code on this PC.",
            AiSource.ClaudeCode => "Clippy will use Claude Code once it's installed and signed in.",
            _ => "No API key is set up yet.",
        };
        var second = draftsOn ? "AI drafts are on." : "AI drafts stay off until you turn them on.";
        return first + "\r\n" + second + "\r\n"
            + "You can open this window again from the tray: AI drafts → " + AiMenuTexts.Setup;
    }
}

public static class AiSetupTexts
{
    public const string Title = "Set up AI drafts";
    public const string KeyHeader = "Anthropic API key";
    public const string KeyIntro = "Clippy writes reply drafts with Claude. It can use an Anthropic API key or Claude Code on this PC.";
    public const string BillingNote = "API keys are billed per token to the Anthropic API account the key belongs to, not to a Claude subscription.";
    public const string StoreEnvButton = "Store this key in Clippy";
    public const string UseSavedButton = "Use this key";
    public const string SaveKeyButton = "Save key";
    public const string CheckButton = "Check";
    public const string DeclineButton = "I don't want to use an API key";
    public const string NextButton = "Next";
    public const string BackButton = "Back";
    public const string CloseButton = "Close";
    public const string PasteDifferentLabel = "Or paste a different key:";
    public const string PasteLabel = "API key:";
    public static string EnvGone { get; } = EnvironmentApiKey.VariableName + " isn't set any more.";

    public const string ClaudeHeader = "Claude Code for Windows";
    public const string ClaudeIntro = "Clippy can use Claude Code on this PC instead. Sign in with your organization's Claude account (for example Claude for Enterprise). Clippy never sees your sign-in.";
    public const string NotInstalled = "Claude Code isn't installed on this PC.";
    public const string InstallButton = "Install Claude Code";
    public const string SignInButton = "Sign in to Claude Code";
    public const string RecheckButton = "Re-check";
    public const string CopyButton = "Copy";
    public const string InstallCommand = "irm https://claude.ai/install.ps1 | iex";
    public const string SetupGuideText = "Claude Code setup guide";
    public const string SetupGuideUrl = "https://code.claude.com/docs/en/setup";
    public const string SignInFailed = "Couldn't open Claude Code.";
    public const string InstallFailed = "Couldn't start the installer. Run the command in PowerShell yourself.";
    public static string InstallNote { get; } =
        "This opens a PowerShell window that runs Anthropic's installer: " + InstallCommand + ". When it's done, press Re-check.";
    public const string SignInNote = "This opens a Claude Code window. Sign in there, type /exit when you're done, then press Re-check.";

    public const string DoneHeader = "Done";
    public const string TurnOnButton = "Turn on AI drafts…";

    /// <summary>Settings tab line for the variable (SPEC 28.10).</summary>
    /// <exception cref="ArgumentNullException">state is null.</exception>
    public static string EnvLine(AiKeyState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var v = EnvironmentApiKey.VariableName;
        return state.Env switch
        {
            EnvKeyStatus.Valid => v + ": " + state.EnvMask + (state.EnvMatchesSaved ? " (the same key is saved)" : ""),
            EnvKeyStatus.Invalid => v + " is set, but it doesn't look like an API key, so Clippy ignores it.",
            _ => v + " isn't set.",
        };
    }

    public const string StoreInClippyButton = "Store in Clippy";
}
