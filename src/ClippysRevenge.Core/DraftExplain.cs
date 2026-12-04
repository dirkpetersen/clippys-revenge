using System.Globalization;
using System.Text.Json.Serialization;
using ModelContextProtocol;

namespace ClippysRevenge.Core;

/// <summary>The exact texts of explain_draft_decision (SPEC 29.3). Fixed sentences with ids, times and numbers only.</summary>
public static class DraftExplainTexts
{
    public const string ToolDescription =
        "Explains what Clippy's automatic AI drafting did with one email and why: drafted (and what happened to the draft since: still in Drafts, replaced, moved to Deleted Items, edited, replied, gone), no reply needed, low confidence (with the confidence and the user's minimum), skipped by a rule (in plain words), failed, or not looked at yet and why (AI drafts off, mailbox off, not in the Inbox, too old, would be skipped, not seen yet). Takes the id from search_emails (or mail.id from query_index). Reads only Clippy's local records: never mail or draft text. For many emails at once, query the clippy_decisions and clippy_drafts views with query_index.";

    public const string IdParameterDescription = "The id of the email (from search_emails).";
    public const string IdRequired = "id is required: the id of an email from search_emails.";
    public const string NotFound = "No indexed email has this id. Use an id from search_emails or query_index (mail.id).";

    public const string AiDraftsOff =
        "AI drafts are turned off, so Clippy doesn't draft replies. Turn them on in the tray menu under AI drafts.";

    public const string MailboxOff =
        "AI drafts are off for this shared mailbox. Turn them on in Settings → AI drafts → Mailboxes.";

    private const string FateNone =
        " Clippy doesn't track this draft (manual drafts and older drafts aren't tracked).";

    /// <summary>The plain-words reason of a rule id (SPEC 19.7). Unknown id: "rule &lt;id&gt;". Null: "an unknown rule".</summary>
    public static string Rule(string? ruleId) => ruleId switch
    {
        null => "an unknown rule",
        DraftRuleIds.Self => "it is from your own address",
        DraftRuleIds.NoReply => "the sender is a no-reply or system address",
        DraftRuleIds.AutoSubject => "the subject marks it as an automatic reply or a delivery notice",
        DraftRuleIds.Excluded => "the sender is on your \"Never draft for\" list",
        DraftRuleIds.NotIncluded => "the sender isn't on your \"Only draft for\" list",
        DraftRuleIds.NotDirect => "you weren't in To or CC (\"Only when I'm in To or CC\" is on)",
        DraftRuleIds.Replied => "you had already replied",
        DraftRuleIds.Gone => "it could no longer be opened in Outlook",
        DraftRuleIds.NotNote => "it isn't an ordinary email (a meeting request, receipt, encrypted mail or similar)",
        DraftRuleIds.List => "it came from a mailing list or bulk sender",
        DraftRuleIds.Auto => "it was sent automatically by a system",
        DraftRuleIds.DraftExists => "your Drafts folder already had a reply to it",
        DraftRuleIds.Revisited =>
            "it arrived in a thread that already had a Clippy draft, so that draft was updated instead",
        _ => "rule " + ruleId,
    };

    /// <param name="decided">Already formatted local time.</param>
    /// <param name="newestDraft">The newest tracked draft's state, or null when none is tracked.</param>
    public static string Drafted(string decided, AiDraftState? newestDraft) =>
        $"Clippy drafted a reply on {decided}." + newestDraft switch
        {
            null => FateNone,
            AiDraftState.Open => " The draft is still in Drafts.",
            AiDraftState.Replaced => " It was replaced by a newer draft when the thread moved on.",
            AiDraftState.Removed => " It was moved to Deleted Items when the thread moved on.",
            AiDraftState.Edited => " You edited it, so Clippy leaves it alone.",
            AiDraftState.Replied => " You replied, so Clippy leaves it alone.",
            AiDraftState.Gone => " It is no longer in Drafts (sent, moved or deleted).",
            _ => " Clippy stopped tracking it.",
        };

    public static string NoReplyNeeded(string decided) =>
        $"Claude read it on {decided} and decided it needs no reply from you.";

    /// <param name="confidence">Already formatted number, or "?".</param>
    /// <param name="min">Already formatted number.</param>
    public static string LowConfidence(string decided, string confidence, string min) =>
        $"Claude read it on {decided}, but its confidence {confidence} was below your minimum of {min}, so no draft was saved. To draft it anyway, select it in Outlook and use \"Draft a reply to the selected email\" in the tray menu.";

    public static string Skipped(string decided, string? ruleId) =>
        $"Clippy skipped it on {decided} without asking Claude: {Rule(ruleId)}.";

    public static string Failed(int attempts, int maxAttempts, string decided) =>
        attempts < maxAttempts
            ? $"Drafting failed {attempts.ToString(CultureInfo.InvariantCulture)} time(s), last on {decided}. Clippy tries again later (at most {maxAttempts.ToString(CultureInfo.InvariantCulture)} attempts)."
            : $"Drafting failed {attempts.ToString(CultureInfo.InvariantCulture)} times, last on {decided}. Clippy has given up on this email.";

    public static string NotInInbox(string folder) =>
        $"Clippy drafts replies only to mail in the Inbox itself; this email is in {folder}.";

    /// <param name="enabled">Already formatted local time, or "never".</param>
    public static string TooOld(int maxAgeDays, string enabled, bool olderThan30Days) =>
        $"Clippy only looks at mail from the last {maxAgeDays.ToString(CultureInfo.InvariantCulture)} days that arrived after AI drafts were turned on ({enabled}); this email is older."
        + (olderThan30Days ? " Clippy also forgets its decisions after 30 days." : "");

    public static string WouldSkip(string? ruleId) =>
        $"Clippy hasn't looked at it yet, and it would skip it: {Rule(ruleId)}.";

    public static string NotYetSeen(int dailyCap) =>
        $"Clippy hasn't looked at it yet. It checks new Inbox mail after each sync; the daily limit of {dailyCap.ToString(CultureInfo.InvariantCulture)} Claude calls or a pause can delay it.";
}

public sealed record DraftExplanationDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("mailbox")] string Mailbox,
    [property: JsonPropertyName("folder")] string Folder,
    [property: JsonPropertyName("received")] string Received,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("explanation")] string Explanation,
    [property: JsonPropertyName("decided")] string? Decided,
    [property: JsonPropertyName("rule")] string? Rule,
    [property: JsonPropertyName("rule_text")] string? RuleText,
    [property: JsonPropertyName("confidence")] double? Confidence,
    [property: JsonPropertyName("min_confidence")] double MinConfidence,
    [property: JsonPropertyName("model_calls")] int? ModelCalls,
    [property: JsonPropertyName("attempts")] int? Attempts,
    [property: JsonPropertyName("drafts")] IReadOnlyList<ExplainedDraftDto> Drafts,
    [property: JsonPropertyName("you_replied")] bool YouReplied,
    [property: JsonPropertyName("sent")] ExplainedSentDto? Sent,
    [property: JsonPropertyName("ai_drafts_on")] bool AiDraftsOn,
    [property: JsonPropertyName("mailbox_ai_drafts_on")] bool MailboxAiDraftsOn);

public sealed record ExplainedDraftDto(
    [property: JsonPropertyName("draft_id")] string DraftId,
    [property: JsonPropertyName("created")] string Created,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("revisits")] IReadOnlyList<ExplainedRevisitDto> Revisits);

public sealed record ExplainedRevisitDto(
    [property: JsonPropertyName("decided")] string Decided,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("model_calls")] int ModelCalls);

public sealed record ExplainedSentDto(
    [property: JsonPropertyName("sent")] string Sent,
    [property: JsonPropertyName("similarity")] double Similarity,
    [property: JsonPropertyName("unchanged")] bool Unchanged);

/// <summary>Logic of explain_draft_decision (SPEC 29.3): what AI drafting did with one email and why, from the
/// index and the current settings only. No COM, no model call, never mail text, subject, sender or draft text.</summary>
public sealed class DraftExplain
{
    private readonly MailboxIndexes _indexes;
    private readonly Func<Settings> _settings;
    private readonly TimeZoneInfo _zone;
    private readonly TimeProvider _time;

    public DraftExplain(MailboxIndexes indexes, Func<Settings> settings, TimeZoneInfo zone, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(zone);
        _indexes = indexes;
        _settings = settings;
        _zone = zone;
        _time = time ?? TimeProvider.System;
    }

    private string T(DateTimeOffset t) =>
        TimeZoneInfo.ConvertTime(t, _zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string N(double d) => d.ToString("0.00#", CultureInfo.InvariantCulture);

    /// <exception cref="McpException">id blank or not in any index.</exception>
    public DraftExplanationDto Explain(string? id)
    {
        var key = id?.Trim();
        if (string.IsNullOrEmpty(key)) throw new McpException(DraftExplainTexts.IdRequired);
        var located = _indexes.Locate(key) ?? throw new McpException(DraftExplainTexts.NotFound);
        var mailbox = located.Mailbox;
        var mail = located.Email;
        var own = mailbox.Length == 0;

        var ix = _indexes.For(mailbox);
        var ownIx = _indexes.For(MailboxIndexes.OwnMailbox);
        var s = _settings();
        var ai = s.AiDrafting;
        var now = _time.GetUtcNow();

        var decision = ix.GetDecision(mail.EntryId);
        var drafts = ix.AiDraftsForSource(mail.EntryId);
        var draftDtos = new List<ExplainedDraftDto>(drafts.Count);
        foreach (var d in drafts)
        {
            var revisits = ix.RevisitsForDraft(d.DraftEntryId)
                .Select(r => new ExplainedRevisitDto(MailQueries.Iso(r.Decided, _zone), r.Outcome, r.ModelCalls))
                .ToList();
            draftDtos.Add(new ExplainedDraftDto(d.DraftEntryId, MailQueries.Iso(d.Created, _zone),
                AiDraftStates.ToDb(d.State), revisits));
        }

        var youReplied = ix.RepliedTo(mail.InternetMessageId, mail.ConversationTopic, mail.EventTime)
            || (!own && ownIx.RepliedTo(mail.InternetMessageId, mail.ConversationTopic, mail.EventTime));
        var sentEdit = ownIx.SentEditFor(mail.InternetMessageId);

        var aiOn = ai.Enabled && ai.HasConsent;
        var mailboxOn = own || DraftWorker.SharedAiEnabled(s, mailbox);

        string status, explanation;
        string? rule = null, ruleText = null;
        if (decision is not null)
        {
            var decided = T(decision.Decided);
            switch (decision.Outcome)
            {
                case AiOutcome.Drafted:
                    status = "drafted";
                    AiDraftState? fate = drafts.Count == 0
                        ? null
                        : drafts.Select((d, i) => (d, i)).OrderBy(x => x.d.Created).ThenBy(x => x.i).Last().d.State;
                    explanation = DraftExplainTexts.Drafted(decided, fate);
                    break;
                case AiOutcome.NoReply:
                    status = "no_reply_needed";
                    explanation = DraftExplainTexts.NoReplyNeeded(decided);
                    break;
                case AiOutcome.LowConfidence:
                    status = "low_confidence";
                    explanation = DraftExplainTexts.LowConfidence(decided,
                        decision.Confidence is { } c ? N(c) : "?", N(ai.MinConfidence));
                    break;
                case AiOutcome.Skipped:
                    status = "skipped";
                    rule = decision.Rule;
                    ruleText = DraftExplainTexts.Rule(rule);
                    explanation = DraftExplainTexts.Skipped(decided, rule);
                    break;
                default:
                    status = "failed";
                    // EmailIndex.MaxDecisionAttempts is the retry limit of DraftCandidates.
                    explanation = DraftExplainTexts.Failed(decision.Attempts, EmailIndex.MaxDecisionAttempts, decided);
                    break;
            }
        }
        else if (!aiOn)
        {
            status = "ai_drafts_off";
            explanation = DraftExplainTexts.AiDraftsOff;
        }
        else if (!mailboxOn)
        {
            status = "mailbox_off";
            explanation = DraftExplainTexts.MailboxOff;
        }
        else if (!string.Equals(mail.Folder, "Inbox", StringComparison.OrdinalIgnoreCase))
        {
            status = "not_in_inbox";
            explanation = DraftExplainTexts.NotInInbox(mail.Folder);
        }
        else if (mail.EventTime < ai.CandidateCutoff(now))
        {
            status = "too_old";
            var enabled = ai.EnabledAtUtc is { } e ? T(e) : "never";
            explanation = DraftExplainTexts.TooOld(ai.MaxAgeDays, enabled, now - mail.EventTime > TimeSpan.FromDays(30));
        }
        else
        {
            var smtp = own ? ownIx.GetMeta("mailbox_smtp")?.Trim() ?? "" : mailbox;
            string? wouldRule = null;
            if (smtp.Length > 0)
            {
                var candidate = new DraftCandidate(mail.EntryId, mail.StoreId, mail.InternetMessageId,
                    mail.ConversationTopic, mail.EventTime, mail.Subject, mail.SenderName, mail.SenderEmail, mail.To, mail.Cc);
                wouldRule = DraftRules.EvaluateIndex(candidate, smtp, ai, () => youReplied);
            }
            if (wouldRule is not null)
            {
                status = "would_skip";
                rule = wouldRule;
                ruleText = DraftExplainTexts.Rule(rule);
                explanation = DraftExplainTexts.WouldSkip(rule);
            }
            else
            {
                status = "not_yet_seen";
                explanation = DraftExplainTexts.NotYetSeen(ai.DailyCap);
            }
        }

        return new DraftExplanationDto(
            mail.EntryId, mailbox, mail.Folder, MailQueries.Iso(mail.EventTime, _zone), status, explanation,
            decision is null ? null : MailQueries.Iso(decision.Decided, _zone),
            rule, ruleText,
            decision?.Confidence, ai.MinConfidence, decision?.ModelCalls, decision?.Attempts,
            draftDtos, youReplied,
            sentEdit is null
                ? null
                : new ExplainedSentDto(MailQueries.Iso(sentEdit.Sent, _zone), sentEdit.Similarity,
                    EditDiff.IsUnchanged(sentEdit.Similarity)),
            aiOn, mailboxOn);
    }
}
