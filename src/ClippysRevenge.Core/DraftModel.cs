using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace ClippysRevenge.Core;

/// <summary>The model abstraction every AI feature calls (SPEC 19.3).</summary>
public interface IDraftModel
{
    /// <summary>Never throws except OperationCanceledException when ct is cancelled. Makes no model call.</summary>
    Task<ModelStatus> CheckAsync(CancellationToken ct);

    /// <summary>
    /// Never throws (ArgumentNullException for a null request aside). Cancellation gives Failed(Cancelled).
    /// </summary>
    Task<ModelResult> RunAsync(ModelRequest request, CancellationToken ct);
}

/// <summary>Token counts of one call (SPEC 19.13). Null = unknown.</summary>
public sealed record TokenUsage(long? Input, long? Output, long? CacheRead, long? CacheCreation)
{
    /// <summary>Input or Output is not null.</summary>
    public bool Known => Input is not null || Output is not null;
}

public enum ModelCallKind { Draft, Manual, Revisit, Rescan, Style }

public sealed record ModelRequest(string SystemPrompt, string UserPrompt, string JsonSchema,
    string Model, string Effort, TimeSpan Timeout, int MaxOutputTokens,
    ModelCallKind Kind = ModelCallKind.Draft, int CachePrefixChars = 0);

public enum ModelFailure { NotInstalled, Timeout, Cancelled, BadInput, BadOutput, NoStructuredOutput, ProcessExit, Http }

public abstract record ModelResult
{
    private ModelResult() { }

    /// <summary>Output is a JSON object, already Clone()d (it outlives its JsonDocument).</summary>
    public sealed record Ok(JsonElement Output, TimeSpan Duration, int? InputTokens, int? OutputTokens,
        TokenUsage? Usage = null) : ModelResult;

    /// <summary>RetryAt null = unknown (the caller waits 60 min, SPEC 19.7).</summary>
    public sealed record RateLimited(DateTimeOffset? RetryAt) : ModelResult;

    public sealed record NotSignedIn : ModelResult;

    /// <summary>Code: the process exit code (ProcessExit) or the HTTP status (Http); else null.</summary>
    public sealed record Failed(ModelFailure Kind, int? Code, TokenUsage? Usage = null) : ModelResult;
}

public sealed record ModelStatus(bool Ready, string Text);

public static class DraftModel
{
    /// <summary>SPEC 19.7 reply schema, compact, property order as in SPEC.</summary>
    public const string ReplySchema =
        """{"type":"object","additionalProperties":false,"required":["needs_reply","confidence","reason"],"properties":{"needs_reply":{"type":"boolean"},"confidence":{"type":"number","minimum":0,"maximum":1},"reply_all":{"type":"boolean"},"body_html":{"type":"string"},"reason":{"type":"string","maxLength":200},"note_for_user":{"type":"string","maxLength":160},"meeting":{"type":"object","additionalProperties":false,"required":["requested"],"properties":{"requested":{"type":"boolean"},"duration_minutes":{"type":"integer","minimum":15,"maximum":480},"earliest_date":{"type":"string","maxLength":10},"latest_date":{"type":"string","maxLength":10},"outside_hours_heading":{"type":"string","maxLength":80},"outside_hours_heading_other":{"type":"string","maxLength":80}}}}}""";

    /// <summary>SPEC 23.7 revisit schema, compact. "meeting" is byte-identical to ReplySchema's meeting object.</summary>
    public const string RevisitSchema =
        """{"type":"object","additionalProperties":false,"required":["action","confidence","reason"],"properties":{"action":{"type":"string","enum":["keep","replace","remove"]},"confidence":{"type":"number","minimum":0,"maximum":1},"reply_all":{"type":"boolean"},"body_html":{"type":"string"},"reason":{"type":"string","maxLength":200},"note_for_user":{"type":"string","maxLength":160},"meeting":{"type":"object","additionalProperties":false,"required":["requested"],"properties":{"requested":{"type":"boolean"},"duration_minutes":{"type":"integer","minimum":15,"maximum":480},"earliest_date":{"type":"string","maxLength":10},"latest_date":{"type":"string","maxLength":10},"outside_hours_heading":{"type":"string","maxLength":80},"outside_hours_heading_other":{"type":"string","maxLength":80}}}}}""";

    /// <summary>SPEC 19.6 style schema (used by M11.6).</summary>
    public const string StyleSchema =
        """{"type":"object","additionalProperties":false,"required":["body_markdown"],"properties":{"body_markdown":{"type":"string"},"meeting_phrasing":{"type":"string","maxLength":600}}}""";

    public const int DraftMaxOutputTokens = 8_000;
    public const int StyleMaxOutputTokens = 16_000;
    public static readonly TimeSpan StyleTimeout = TimeSpan.FromSeconds(600);
    public const int MaxBodyHtmlChars = 50_000;

    /// <summary>SPEC 25.4: note_for_user maxLength and parse cut.</summary>
    public const int MaxNoteChars = 160;

    /// <summary>note_for_user of a model output object: null when absent, not a string, or blank;
    /// else DraftPrompt.Cut(value.Trim(), MaxNoteChars). Never throws.</summary>
    internal static string? ParseNote(JsonElement output)
    {
        try
        {
            if (output.ValueKind != JsonValueKind.Object) return null;
            if (!output.TryGetProperty("note_for_user", out var v) || v.ValueKind != JsonValueKind.String) return null;
            var s = v.GetString();
            return string.IsNullOrWhiteSpace(s) ? null : DraftPrompt.Cut(s.Trim(), MaxNoteChars);
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>The validated, used part of a reply. `reason` is validated for type and then dropped (SPEC 19.7).
/// Meeting: null when no meeting was asked (SPEC 19.7, 21.6).</summary>
/// <param name="NoteForUser">SPEC 25.4: the model's note for the user (trimmed, cut), or null. Untrusted plain text;
/// only DraftReasonLine.Html may turn it into HTML. Never log it.</param>
public sealed record DraftReply(bool NeedsReply, double Confidence, bool? ReplyAll, string? BodyHtml,
    MeetingAsk? Meeting = null, string? NoteForUser = null)
{
    /// <summary>Null when invalid (the caller treats it as BadOutput). Never throws.</summary>
    public static DraftReply? Parse(JsonElement output)
    {
        try
        {
            if (output.ValueKind != JsonValueKind.Object) return null;

            if (!output.TryGetProperty("needs_reply", out var nr)
                || (nr.ValueKind != JsonValueKind.True && nr.ValueKind != JsonValueKind.False)) return null;
            var needsReply = nr.ValueKind == JsonValueKind.True;

            if (!output.TryGetProperty("confidence", out var cf) || cf.ValueKind != JsonValueKind.Number) return null;
            if (!cf.TryGetDouble(out var confidence) || !double.IsFinite(confidence)
                || confidence < 0.0 || confidence > 1.0) return null;

            bool? replyAll = null;
            if (output.TryGetProperty("reply_all", out var ra) && ra.ValueKind != JsonValueKind.Null)
            {
                if (ra.ValueKind != JsonValueKind.True && ra.ValueKind != JsonValueKind.False) return null;
                replyAll = ra.ValueKind == JsonValueKind.True;
            }

            string? body = null;
            if (output.TryGetProperty("body_html", out var bh) && bh.ValueKind != JsonValueKind.Null)
            {
                if (bh.ValueKind != JsonValueKind.String) return null;
                body = bh.GetString();
                if (body is not null && body.Length > DraftModel.MaxBodyHtmlChars) return null;
            }

            if (output.TryGetProperty("reason", out var rs) && rs.ValueKind != JsonValueKind.Null
                && rs.ValueKind != JsonValueKind.String) return null;

            if (needsReply && string.IsNullOrWhiteSpace(body)) return null;

            MeetingAsk? meetingAsk = null;
            if (output.TryGetProperty("meeting", out var mt)) meetingAsk = MeetingAsk.Parse(mt);

            return new DraftReply(needsReply, confidence, replyAll, body, meetingAsk, DraftModel.ParseNote(output));
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>What the model said about a meeting (SPEC 19.7, 21.6). Only built when meeting.requested is true.</summary>
/// <param name="DurationMinutes">An integer in 15-480, else null (the caller uses DefaultDurationMinutes).</param>
/// <param name="EarliestDate">Exactly yyyy-MM-dd and a real date, else null.</param>
/// <param name="LatestDate">Same rule as EarliestDate. Not compared with EarliestDate here (M13.4 does the range).</param>
/// <param name="OutsideHoursHeading">The model's string as sent (not cleaned), or null when absent / not a string.
/// Cleaning and the fallback to the default heading are SPEC 21.4's rule, applied where the heading is used (M13.1/M13.4).</param>
public sealed record MeetingAsk(int? DurationMinutes, DateOnly? EarliestDate, DateOnly? LatestDate, string? OutsideHoursHeading,
    string? OutsideHoursHeadingOther = null)
{
    public const int DefaultDurationMinutes = 60;
    public const int MinDurationMinutes = 15;
    public const int MaxDurationMinutes = 480;

    /// <summary>The "meeting" property value. Null when it isn't an object or requested isn't JSON true.
    /// Never throws (any exception gives null).</summary>
    public static MeetingAsk? Parse(JsonElement meeting)
    {
        try
        {
            if (meeting.ValueKind != JsonValueKind.Object) return null;
            if (!meeting.TryGetProperty("requested", out var rq) || rq.ValueKind != JsonValueKind.True) return null;

            int? duration = null;
            if (meeting.TryGetProperty("duration_minutes", out var dm) && dm.ValueKind == JsonValueKind.Number
                && dm.TryGetInt32(out var mins) && mins >= MinDurationMinutes && mins <= MaxDurationMinutes)
                duration = mins;

            string? heading = null;
            if (meeting.TryGetProperty("outside_hours_heading", out var oh) && oh.ValueKind == JsonValueKind.String)
                heading = oh.GetString();

            string? headingOther = null;
            if (meeting.TryGetProperty("outside_hours_heading_other", out var oho) && oho.ValueKind == JsonValueKind.String)
                headingOther = oho.GetString();

            return new MeetingAsk(duration, Date(meeting, "earliest_date"), Date(meeting, "latest_date"), heading,
                headingOther);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static DateOnly? Date(JsonElement meeting, string name)
    {
        if (!meeting.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return null;
        var s = v.GetString();
        if (s is null || s.Length != 10) return null;
        for (var i = 0; i < 10; i++)
        {
            var c = s[i];
            if (i is 4 or 7 ? c != '-' : c is < '0' or > '9') return null;
        }
        return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }
}

/// <summary>Picks the source (saved key, environment key or Claude Code) on every call (SPEC 28.2, 19.3).
/// A failure of the chosen source is the result: there is no fall-through.</summary>
public sealed class DraftModelSwitch : IDraftModel
{
    public const string ApiKeyUnavailableText = "✗ The API key backend isn't available in this version.";

    private readonly Func<AiDraftingSettings> _settings;
    private readonly IDraftModel _claudeCode;
    private readonly IDraftModel? _savedKey;
    private readonly IDraftModel? _environmentKey;
    private readonly Func<bool> _hasSavedKey;
    private readonly Func<bool> _hasEnvironmentKey;
    private readonly Action<AiSource>? _sourceChanged;
    private readonly ILogger? _log;
    private int _lastSource = -1;      // AiSource of the last Check/Run that chose one other than None; -1 = none yet
    private int _lastRunSource;        // last RunAsync source + 1; 0 = none yet

    /// <param name="savedKey">AnthropicApiModel over SettingsStore.LoadApiKey, or null.</param>
    /// <param name="environmentKey">AnthropicApiModel over EnvironmentApiKey.Read (origin Environment), or null.</param>
    /// <param name="hasSavedKey">True when a valid saved key exists. A throw counts as false.</param>
    /// <param name="hasEnvironmentKey">EnvironmentApiKey.Read() is not null. A throw counts as false.</param>
    /// <param name="sourceChanged">Called after a RunAsync whose source differs from the previous RunAsync's.
    /// Exceptions from it are caught and logged (type name only).</param>
    /// <exception cref="ArgumentNullException">settings, claudeCode, hasSavedKey or hasEnvironmentKey is null.</exception>
    public DraftModelSwitch(Func<AiDraftingSettings> settings, IDraftModel claudeCode, IDraftModel? savedKey,
        IDraftModel? environmentKey, Func<bool> hasSavedKey, Func<bool> hasEnvironmentKey,
        Action<AiSource>? sourceChanged = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(claudeCode);
        ArgumentNullException.ThrowIfNull(hasSavedKey);
        ArgumentNullException.ThrowIfNull(hasEnvironmentKey);
        _settings = settings;
        _claudeCode = claudeCode;
        _savedKey = savedKey;
        _environmentKey = environmentKey;
        _hasSavedKey = hasSavedKey;
        _hasEnvironmentKey = hasEnvironmentKey;
        _sourceChanged = sourceChanged;
        _log = logger;
    }

    /// <summary>The source of the last CheckAsync or RunAsync that chose a source other than None; null before.</summary>
    public AiSource? LastSource => Volatile.Read(ref _lastSource) is var v and >= 0 ? (AiSource)v : null;

    /// <summary>AiSourceChooser.Choose(settings().Backend, hasSavedKey(), hasEnvironmentKey()). Never throws
    /// (a throwing settings() gives ClaudeCode).</summary>
    public AiSource ChooseSource()
    {
        AiBackend backend;
        try
        {
            backend = _settings().Backend;
        }
        catch (Exception ex)
        {
            _log?.LogDebug("AI source: couldn't read the settings ({Type}).", ex.GetType().Name);
            return AiSource.ClaudeCode;
        }
        return AiSourceChooser.Choose(backend, Probe(_hasSavedKey), Probe(_hasEnvironmentKey));
    }

    private bool Probe(Func<bool> f)
    {
        try
        {
            return f();
        }
        catch (Exception ex)
        {
            _log?.LogDebug("AI source: couldn't check for a key ({Type}).", ex.GetType().Name);
            return false;
        }
    }

    public Task<ModelStatus> CheckAsync(CancellationToken ct)
    {
        var source = ChooseSource();
        if (source == AiSource.None) return Task.FromResult(new ModelStatus(false, AnthropicApiStatusTexts.NoKeyAnywhere));
        Volatile.Write(ref _lastSource, (int)source);
        switch (source)
        {
            case AiSource.SavedKey:
                return _savedKey is null ? Unavailable() : _savedKey.CheckAsync(ct);
            case AiSource.EnvironmentKey:
                return _environmentKey is null ? Unavailable() : _environmentKey.CheckAsync(ct);
            default:
                return _claudeCode.CheckAsync(ct);
        }

        static Task<ModelStatus> Unavailable() => Task.FromResult(new ModelStatus(false, ApiKeyUnavailableText));
    }

    public Task<ModelResult> RunAsync(ModelRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var source = ChooseSource();
        if (source == AiSource.None) return Task.FromResult<ModelResult>(new ModelResult.NotSignedIn());
        Volatile.Write(ref _lastSource, (int)source);
        NoteRunSource(source);
        var inner = source switch
        {
            AiSource.SavedKey => _savedKey,
            AiSource.EnvironmentKey => _environmentKey,
            _ => _claudeCode,
        };
        return inner is null
            ? Task.FromResult<ModelResult>(new ModelResult.Failed(ModelFailure.NotInstalled, null))
            : inner.RunAsync(request, ct);
    }

    private void NoteRunSource(AiSource source)
    {
        if (Interlocked.Exchange(ref _lastRunSource, (int)source + 1) == (int)source + 1) return;
        _log?.LogInformation("AI drafts: using {Source}.", source.ToString());
        if (_sourceChanged is null) return;
        try
        {
            _sourceChanged(source);
        }
        catch (Exception ex)
        {
            _log?.LogDebug("AI source: the change callback failed ({Type}).", ex.GetType().Name);
        }
    }
}
