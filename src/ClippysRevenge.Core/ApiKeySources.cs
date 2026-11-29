using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace ClippysRevenge.Core;

public enum EnvKeyStatus { NotSet, Valid, Invalid }

/// <summary>Reads ANTHROPIC_API_KEY per call (SPEC 28.3). Thread-safe. Never throws.</summary>
public sealed class EnvironmentApiKey
{
    public const string VariableName = "ANTHROPIC_API_KEY";
    public const string InvalidWarning =
        "AI drafts: " + VariableName + " is set but doesn't look like an API key, so Clippy ignores it.";

    private readonly Func<string, string?> _processEnv;
    private readonly Func<string, string?>? _userEnv;
    private readonly ILogger? _logger;
    private int _warned;
    private string? _lastValid;

    /// <param name="processEnv">Environment.GetEnvironmentVariable (process).</param>
    /// <param name="userEnv">The user environment (HKCU\Environment) or null.</param>
    /// <exception cref="ArgumentNullException">processEnv is null.</exception>
    public EnvironmentApiKey(Func<string, string?> processEnv, Func<string, string?>? userEnv, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(processEnv);
        _processEnv = processEnv;
        _userEnv = userEnv;
        _logger = logger;
    }

    /// <summary>The last key Read() returned (null before). In memory only; for log redaction.</summary>
    public string? LastValid => Volatile.Read(ref _lastValid);

    public EnvKeyStatus Status() => Evaluate(out _);

    /// <summary>The trimmed key when Status() would be Valid, else null. Updates LastValid when non-null.</summary>
    public string? Read()
    {
        if (Evaluate(out var key) != EnvKeyStatus.Valid) return null;
        Volatile.Write(ref _lastValid, key);
        return key;
    }

    private EnvKeyStatus Evaluate(out string? key)
    {
        key = null;
        var candidate = Lookup(_processEnv);
        if (string.IsNullOrWhiteSpace(candidate) && _userEnv is not null) candidate = Lookup(_userEnv);
        if (string.IsNullOrWhiteSpace(candidate)) return EnvKeyStatus.NotSet;
        var trimmed = candidate.Trim();
        if (SettingsStore.IsValidApiKeyFormat(trimmed))
        {
            key = trimmed;
            return EnvKeyStatus.Valid;
        }
        if (Interlocked.Exchange(ref _warned, 1) == 0) _logger?.LogWarning(InvalidWarning);
        return EnvKeyStatus.Invalid;
    }

    private static string? Lookup(Func<string, string?> f)
    {
        try { return f(VariableName); }
        catch { return null; }
    }
}

public static class ApiKeyMask
{
    private const string Ellipsis = "…";

    /// <summary>SPEC 28.7. Trimmed key: "sk-ant-" prefix (ordinal) and length >= 15 -> "sk-ant-…" + last 4;
    /// else length >= 12 -> "…" + last 4; else "…". Null or blank -> "…".</summary>
    public static string Mask(string? key)
    {
        var k = key?.Trim();
        if (string.IsNullOrEmpty(k)) return Ellipsis;
        if (k.StartsWith("sk-ant-", StringComparison.Ordinal) && k.Length >= 15) return "sk-ant-" + Ellipsis + k[^4..];
        if (k.Length >= 12) return Ellipsis + k[^4..];
        return Ellipsis;
    }
}

public enum ApiKeyFieldAction { Nothing, Keep, Save }

public static class ApiKeyField
{
    public const string Placeholder = "************";

    /// <summary>Trimmed text empty -> Nothing; only '*' chars -> Keep when keySaved, else Nothing; else Save.</summary>
    public static ApiKeyFieldAction Decide(string? boxText, bool keySaved)
    {
        var t = boxText?.Trim();
        if (string.IsNullOrEmpty(t)) return ApiKeyFieldAction.Nothing;
        if (t.All(c => c == '*')) return keySaved ? ApiKeyFieldAction.Keep : ApiKeyFieldAction.Nothing;
        return ApiKeyFieldAction.Save;
    }

    /// <summary>Placeholder when keySaved, else "".</summary>
    public static string TextFor(bool keySaved) => keySaved ? Placeholder : "";
}

/// <summary>What the UI may know about the keys (SPEC 28.7). Never holds a key.</summary>
public sealed record AiKeyState(bool KeySaved, bool SavedUnreadable, EnvKeyStatus Env, string? EnvMask, bool EnvMatchesSaved)
{
    public static AiKeyState None { get; } = new(false, false, EnvKeyStatus.NotSet, null, false);
}

public static class AiKeyStates
{
    /// <exception cref="ArgumentNullException">loadSaved or env is null.</exception>
    public static AiKeyState Read(Func<string?> loadSaved, EnvironmentApiKey env)
    {
        ArgumentNullException.ThrowIfNull(loadSaved);
        ArgumentNullException.ThrowIfNull(env);
        string? saved = null;
        bool unreadable = false;
        try { saved = loadSaved(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            unreadable = true;
        }
        if (saved is not null && !SettingsStore.IsValidApiKeyFormat(saved)) saved = null;

        var envKey = env.Read();
        var status = env.Status();
        if (envKey is null && status == EnvKeyStatus.Valid) status = EnvKeyStatus.Invalid; // changed between calls
        return new AiKeyState(
            saved is not null,
            unreadable,
            status,
            status == EnvKeyStatus.Valid ? ApiKeyMask.Mask(envKey) : null,
            saved is not null && envKey is not null && string.Equals(saved, envKey, StringComparison.Ordinal));
    }
}

public enum AiSource { None, SavedKey, EnvironmentKey, ClaudeCode }

/// <summary>Which key an AnthropicApiModel instance holds (SPEC 28.4).</summary>
public enum ApiKeyOrigin { Saved, Environment }

public static class AiSourceChooser
{
    /// <summary>The SPEC 28.2 table. An undefined backend counts as Auto.</summary>
    public static AiSource Choose(AiBackend backend, bool hasSavedKey, bool hasEnvironmentKey)
    {
        if (backend == AiBackend.ClaudeCode) return AiSource.ClaudeCode;
        if (hasSavedKey) return AiSource.SavedKey;
        if (hasEnvironmentKey) return AiSource.EnvironmentKey;
        return backend == AiBackend.ApiKey ? AiSource.None : AiSource.ClaudeCode;
    }
}

public static class AiSourceTexts
{
    public static string MenuLine(AiSource source) => source switch
    {
        AiSource.SavedKey => "Uses the saved API key",
        AiSource.EnvironmentKey => "Uses the API key from " + EnvironmentApiKey.VariableName,
        AiSource.ClaudeCode => "Uses Claude Code",
        _ => "",
    };

    public static string Event(AiSource source) => source switch
    {
        AiSource.SavedKey => "AI drafts now use the saved API key",
        AiSource.EnvironmentKey => "AI drafts now use the API key from " + EnvironmentApiKey.VariableName,
        AiSource.ClaudeCode => "AI drafts now use Claude Code",
        _ => "",
    };
}
