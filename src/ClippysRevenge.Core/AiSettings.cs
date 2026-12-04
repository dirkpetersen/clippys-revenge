using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace ClippysRevenge.Core;

public enum AiBackend { ClaudeCode, ApiKey, Auto }

/// <summary>SPEC 19.2. Mutable settings data; deep-copied with Settings.Clone/CopyFrom.</summary>
public sealed partial class AiDraftingSettings
{
    public const string DefaultModel = "opus";
    /// <summary>The pre-M16.1 default; MigrateLegacyModel turns exactly this into DefaultModel.</summary>
    public const string LegacyDefaultModel = "claude-opus-5-5";
    public const string ModelMessage =
        "Must be a model name like opus or claude-opus-5-5: up to 64 letters, digits, '.', '_', '-', '[' or ']', starting with a letter.";
    public const string DefaultEffort = "medium";
    public static IReadOnlyList<string> Efforts { get; } = ["low", "medium", "high", "xhigh", "max"];
    public const int MaxModelLength = 64;
    public const int DefaultDailyCap = 30, MinDailyCap = 1, MaxDailyCap = 500;
    public const double DefaultMinConfidence = 0.6;
    public const int DefaultMaxAgeDays = 2, MinMaxAgeDays = 1, MaxMaxAgeDays = 14;
    public const int DefaultTimeoutSeconds = 180, MinTimeoutSeconds = 30, MaxTimeoutSeconds = 900;
    public const int DefaultMeetingTimeOptions = 5, MinMeetingTimeOptions = 1, MaxMeetingTimeOptions = 10;
    public const int MaxSenderEntries = 200;
    public const string FieldPrefix = "AiDrafting";

    public const string ConsentRequiredMessage =
        "Turn on AI drafts from the tray or Settings so Clippy can ask for your consent first.";

    public bool Enabled { get; set; }
    public DateTimeOffset? ConsentedAtUtc { get; set; }
    public DateTimeOffset? EnabledAtUtc { get; set; }
    public const string BackendMessage = "Must be Auto, ClaudeCode or ApiKey.";
    public AiBackend Backend { get; set; } = AiBackend.Auto;

    /// <summary>Internal (SPEC 28.5): true once the backend was chosen in the UI or migrated. Not in the Settings window.</summary>
    public bool BackendChosen { get; set; }
    public string Model { get; set; } = DefaultModel;
    public string Effort { get; set; } = DefaultEffort;
    public int DailyCap { get; set; } = DefaultDailyCap;
    public double MinConfidence { get; set; } = DefaultMinConfidence;
    public int MaxAgeDays { get; set; } = DefaultMaxAgeDays;
    public bool RequireDirectRecipient { get; set; } = true;
    public List<string> ExcludeSenders { get; set; } = [];
    public List<string> IncludeOnlySenders { get; set; } = [];
    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;
    public string ClaudeCliPath { get; set; } = "";
    public bool AutoRegenerateStyle { get; set; } = true;

    /// <summary>Offer free times in drafts that answer a meeting request (SPEC 19.2, 21.6).</summary>
    public bool MeetingTimes { get; set; } = true;

    /// <summary>1-10 options per draft, both lists together (SPEC 19.2, 21.4).</summary>
    public int MeetingTimeOptions { get; set; } = DefaultMeetingTimeOptions;

    /// <summary>Revisit Clippy's own unsent AI drafts when the thread moves on (SPEC 19.2, 23).</summary>
    public bool ReviseDrafts { get; set; } = true;

    /// <summary>Add up to 5 related earlier emails from the local index to drafting prompts (SPEC 19.2, 25.3).</summary>
    public bool RelatedMail { get; set; } = true;

    /// <summary>Start each AI draft with a highlighted note on why it was drafted (SPEC 19.2, 25.4).</summary>
    public bool ReasonLine { get; set; } = true;

    /// <summary>Internal: the one-time related-mail notice was shown (SPEC 25.3). Not in the Settings window.</summary>
    public bool RelatedMailNoticeShown { get; set; }

    /// <summary>Read attachment text and synced OneDrive/SharePoint files into drafting prompts (SPEC 19.2, 26).</summary>
    public bool ReadAttachments { get; set; } = true;

    /// <summary>Internal: the one-time attachments notice was shown (SPEC 26.10). Not in the Settings window.</summary>
    public bool AttachmentsNoticeShown { get; set; }

    /// <summary>Keep redacted draft/sent pairs of sent AI drafts for the style skill (SPEC 19.2, 27).</summary>
    public bool LearnFromEdits { get; set; } = true;

    /// <summary>SPEC 29.8: the automatic style update is also due after 10 edited drafts. Default true.</summary>
    public bool RelearnFromEdits { get; set; } = true;

    /// <summary>Internal: the one-time edits notice was shown (SPEC 27.6). Not in the Settings window.</summary>
    public bool EditsNoticeShown { get; set; }

    [JsonIgnore] public bool HasConsent => ConsentedAtUtc is not null;

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9._\[\]-]*\z")]
    private static partial Regex ModelRegex();

    /// <summary>The one model-name rule (settings validation and CLI arguments).</summary>
    internal static bool IsValidModelName(string? model) =>
        model is not null && model.Length > 0 && model.Length <= MaxModelLength && ModelRegex().IsMatch(model);

    /// <summary>Sets ConsentedAtUtc to nowUtc (converted to UTC) when it is null. Never changes or clears an existing value.</summary>
    public void RecordConsent(DateTimeOffset nowUtc) => ConsentedAtUtc ??= nowUtc.ToUniversalTime();

    /// <summary>
    /// The one way UI code turns automatic drafting on or off. Turning it on (false to true) sets
    /// EnabledAtUtc = nowUtc (UTC). true to true and turning it off leave EnabledAtUtc unchanged.
    /// </summary>
    /// <exception cref="InvalidOperationException">enabled is true and HasConsent is false. Nothing is changed.</exception>
    public void SetEnabled(bool enabled, DateTimeOffset nowUtc)
    {
        if (enabled)
        {
            if (!HasConsent) throw new InvalidOperationException(ConsentRequiredMessage);
            if (!Enabled) EnabledAtUtc = nowUtc.ToUniversalTime();
        }
        Enabled = enabled;
    }

    /// <summary>
    /// The oldest receive time a candidate may have (SPEC 19.7): max(nowUtc - MaxAgeDays, EnabledAtUtc ?? nowUtc).
    /// A null EnabledAtUtc gives nowUtc, so no existing mail qualifies. Result is UTC.
    /// </summary>
    public DateTimeOffset CandidateCutoff(DateTimeOffset nowUtc)
    {
        var now = nowUtc.ToUniversalTime();
        var byAge = now - TimeSpan.FromDays(MaxAgeDays);
        var enabledAt = EnabledAtUtc?.ToUniversalTime() ?? now;
        return byAge > enabledAt ? byAge : enabledAt;
    }

    /// <summary>Errors with fields "AiDrafting.&lt;Name&gt;", in the order of SPEC 19.2's table. Never throws, never mutates.</summary>
    public IReadOnlyList<SettingsError> Validate()
    {
        var e = new List<SettingsError>();
        void Add(string f, string m) => e.Add(new SettingsError($"{FieldPrefix}.{f}", m));

        if (Enabled && ConsentedAtUtc is null) Add("Enabled", ConsentRequiredMessage);
        if (!Enum.IsDefined(Backend)) Add("Backend", BackendMessage);
        if (!IsValidModelName(Model))
            Add("Model", ModelMessage);
        if (Effort is null || !Efforts.Contains(Effort, StringComparer.Ordinal))
            Add("Effort", "Must be low, medium, high, xhigh or max.");
        if (DailyCap < MinDailyCap || DailyCap > MaxDailyCap) Add("DailyCap", "Must be between 1 and 500.");
        if (double.IsNaN(MinConfidence) || double.IsInfinity(MinConfidence) || MinConfidence < 0.0 || MinConfidence > 1.0)
            Add("MinConfidence", "Must be between 0 and 1.");
        if (MaxAgeDays < MinMaxAgeDays || MaxAgeDays > MaxMaxAgeDays) Add("MaxAgeDays", "Must be between 1 and 14.");
        ValidateSenders("ExcludeSenders", ExcludeSenders, e);
        ValidateSenders("IncludeOnlySenders", IncludeOnlySenders, e);
        if (TimeoutSeconds < MinTimeoutSeconds || TimeoutSeconds > MaxTimeoutSeconds)
            Add("TimeoutSeconds", "Must be between 30 and 900.");

        if (!string.IsNullOrWhiteSpace(ClaudeCliPath))
        {
            var path = ClaudeCliPath.Trim();
            var pathError = Settings.PathError(path);
            if (pathError is not null) Add("ClaudeCliPath", pathError);
            // ClaudeCliLocator rejects '/' in Windows paths; on other OSes (Core tests) '/' is the separator.
            else if (OperatingSystem.IsWindows() && path.Contains('/')) Add("ClaudeCliPath", "Use backslashes in the Claude Code path.");
            else
            {
                var ext = Path.GetExtension(path);
                if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".js", StringComparison.OrdinalIgnoreCase))
                    Add("ClaudeCliPath", "Must be the path of claude.exe or of Claude Code's cli.js.");
            }
        }

        if (MeetingTimeOptions < MinMeetingTimeOptions || MeetingTimeOptions > MaxMeetingTimeOptions)
            Add("MeetingTimeOptions", "Must be between 1 and 10.");
        return e;
    }

    private static void ValidateSenders(string name, List<string>? list, List<SettingsError> e)
    {
        var field = $"{FieldPrefix}.{name}";
        if (list is null)
        {
            e.Add(new SettingsError(field, "Must not be empty."));
            return;
        }
        if (list.Count > MaxSenderEntries) e.Add(new SettingsError(field, "At most 200 entries."));
        for (int i = 0; i < list.Count; i++)
        {
            var entry = list[i];
            if (string.IsNullOrWhiteSpace(entry))
                e.Add(new SettingsError($"{field}[{i}]", "Must not be empty."));
            else if (!SenderPattern.TryParse(entry, out _))
                e.Add(new SettingsError($"{field}[{i}]", "Must be an email address or a domain like example.org."));
        }
    }

    /// <summary>SPEC 19.2 migration. Model == LegacyDefaultModel (ordinal) becomes DefaultModel; returns true then.
    /// Any other value (incl. null, "Claude-Opus-5-5", " claude-opus-5-5") is left alone; returns false. Never throws.</summary>
    internal bool MigrateLegacyModel()
    {
        if (!string.Equals(Model, LegacyDefaultModel, StringComparison.Ordinal)) return false;
        Model = DefaultModel;
        return true;
    }

    /// <summary>SPEC 28.5. Sets Backend and BackendChosen = true.</summary>
    /// <exception cref="ArgumentOutOfRangeException">backend isn't a defined AiBackend. Nothing changes.</exception>
    public void ChooseBackend(AiBackend backend)
    {
        if (!Enum.IsDefined(backend)) throw new ArgumentOutOfRangeException(nameof(backend));
        Backend = backend;
        BackendChosen = true;
    }

    /// <summary>SPEC 28.5. When BackendChosen is false: sets it true and returns true (the caller saves); if Backend == ClaudeCode and
    /// !apiKeyFileExists, also sets Backend = Auto. When already chosen, returns false. Never throws.</summary>
    internal bool MigrateBackend(bool apiKeyFileExists)
    {
        if (BackendChosen) return false;
        BackendChosen = true;
        if (Backend == AiBackend.ClaudeCode && !apiKeyFileExists) Backend = AiBackend.Auto;
        return true;   // BackendChosen flipped, so the caller saves (a kept ClaudeCode must not be migrated again later)
    }

    /// <summary>After deserialization: null Model/Effort become defaults, null lists become [], null ClaudeCliPath becomes "". Null list entries stay (Validate reports them).</summary>
    internal void FillDefaults()
    {
        Model ??= DefaultModel;
        Effort ??= DefaultEffort;
        ExcludeSenders ??= [];
        IncludeOnlySenders ??= [];
        ClaudeCliPath ??= "";
    }
}

/// <summary>SPEC 19.3 "Model aliases". The newest model of a line. Pure.</summary>
public static class ModelAliases
{
    public const string Opus = "opus", Sonnet = "sonnet", Haiku = "haiku";
    public static IReadOnlyList<string> All { get; } = [Opus, Sonnet, Haiku];

    /// <summary>Exactly "opus", "sonnet" or "haiku" (ordinal, lower-case, no trimming). False for null.</summary>
    public static bool IsAlias([NotNullWhen(true)] string? model) =>
        model is Opus or Sonnet or Haiku;

    /// <summary>The built-in id used when the lookup fails.</summary>
    /// <exception cref="ArgumentException">alias isn't one of All.</exception>
    public static string Fallback(string alias) => alias switch
    {
        Opus => "claude-opus-5-5",
        Sonnet => "claude-sonnet-5-5",
        Haiku => "claude-haiku-5-5",
        _ => throw new ArgumentException("Not a model alias.", nameof(alias)),
    };
}

/// <summary>One ExcludeSenders / IncludeOnlySenders entry: an address, or a domain that also matches its subdomains (SPEC 19.2, 19.7).</summary>
public readonly record struct SenderPattern(string Value, bool IsDomain)
{
    public const int MaxDomainLength = 253;

    /// <summary>
    /// Trims the entry. "@domain" or a string without '@' is a domain. A string containing '@' (not at index 0)
    /// is an address, valid per EmailAddress.IsValid. Value is lower-case (invariant). False for null/blank/invalid.
    /// </summary>
    public static bool TryParse(string? entry, out SenderPattern pattern)
    {
        pattern = default;
        var t = entry?.Trim();
        if (string.IsNullOrEmpty(t)) return false;
        var at = t.IndexOf('@');
        if (at == 0)
        {
            var d = t[1..];
            if (!IsValidDomain(d)) return false;
            pattern = new SenderPattern(d.ToLowerInvariant(), true);
            return true;
        }
        if (at > 0)
        {
            if (!EmailAddress.IsValid(t)) return false;
            pattern = new SenderPattern(t.ToLowerInvariant(), false);
            return true;
        }
        if (!IsValidDomain(t)) return false;
        pattern = new SenderPattern(t.ToLowerInvariant(), true);
        return true;
    }

    /// <summary>
    /// address is trimmed and lower-cased. An address pattern matches the same address exactly. A domain pattern
    /// matches when the part after the last '@' equals Value or ends with "." + Value. False for null, blank or a
    /// string without '@'.
    /// </summary>
    public bool Matches(string? address)
    {
        var a = address?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(a) || Value is null) return false;
        var at = a.LastIndexOf('@');
        if (at < 0) return false;
        if (!IsDomain) return string.Equals(a, Value, StringComparison.Ordinal);
        var domain = a[(at + 1)..];
        return domain == Value || domain.EndsWith("." + Value, StringComparison.Ordinal);
    }

    private static bool IsValidDomain(string d)
    {
        if (d.Length is < 1 or > MaxDomainLength) return false;
        var labels = d.Split('.');
        if (labels.Length < 2) return false;
        foreach (var l in labels)
        {
            if (l.Length is < 1 or > 63) return false;
            if (l[0] == '-' || l[^1] == '-') return false;
            foreach (var c in l)
                if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-')) return false;
        }
        return true;
    }
}
