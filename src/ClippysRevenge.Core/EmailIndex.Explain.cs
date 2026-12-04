using Dapper;

namespace ClippysRevenge.Core;

/// <summary>One ai_revisits row: time, stored outcome text and model calls (SPEC 29.3). No text of any kind.</summary>
public sealed record AiRevisitRow(DateTimeOffset Decided, string Outcome, int ModelCalls);

/// <summary>Numbers of one ai_edits row: when the AI draft was sent and how similar the sent text was (SPEC 29.3).</summary>
public sealed record SentEditInfo(DateTimeOffset Sent, double Similarity);

// Read-only members behind explain_draft_decision (SPEC 29.3). Ids, times and numbers only.
public sealed partial class EmailIndex
{
    /// <summary>Every ai_drafts row with source_entry_id = sourceEntryId, oldest first (created ASC, draft_entry_id ASC).</summary>
    /// <exception cref="ArgumentException">sourceEntryId null or empty.</exception>
    public IReadOnlyList<AiDraftRecord> AiDraftsForSource(string sourceEntryId)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceEntryId);
        using var conn = OpenConnection();
        return conn.Query<AiDraftRow>(
                """
                SELECT draft_entry_id AS DraftEntryId, source_entry_id AS SourceEntryId, created AS Created,
                       fingerprint AS Fingerprint, checked AS Checked, state AS State, attempts AS Attempts, updated AS Updated
                FROM ai_drafts WHERE source_entry_id = @sourceEntryId
                ORDER BY created ASC, draft_entry_id ASC
                """, new { sourceEntryId })
            .Select(r => r.ToRecord())
            .ToList();
    }

    /// <summary>ai_revisits rows of one draft, oldest first (decided ASC, id ASC). Outcome is the stored text.</summary>
    /// <exception cref="ArgumentException">draftEntryId null or empty.</exception>
    public IReadOnlyList<AiRevisitRow> RevisitsForDraft(string draftEntryId)
    {
        ArgumentException.ThrowIfNullOrEmpty(draftEntryId);
        using var conn = OpenConnection();
        return conn.Query<RevisitRowRaw>(
                "SELECT decided AS Decided, outcome AS Outcome, model_calls AS ModelCalls FROM ai_revisits " +
                "WHERE draft_entry_id = @draftEntryId ORDER BY decided ASC, id ASC", new { draftEntryId })
            .Select(r => new AiRevisitRow(DateTimeOffset.FromUnixTimeSeconds(r.Decided), r.Outcome, (int)r.ModelCalls))
            .ToList();
    }

    /// <summary>The newest ai_edits row (by sent DESC) whose sent email (emails.entry_id = ai_edits.sent_entry_id)
    /// has in_reply_to = sourceImid. Null when sourceImid is null/blank or there is none. Numbers only.</summary>
    public SentEditInfo? SentEditFor(string? sourceImid)
    {
        var imid = Trimmed(sourceImid);
        if (imid is null) return null;
        using var conn = OpenConnection();
        var r = conn.QueryFirstOrDefault<SentEditRaw>(
            "SELECT a.sent AS Sent, a.similarity AS Similarity FROM ai_edits a " +
            "JOIN emails e ON e.entry_id = a.sent_entry_id WHERE e.in_reply_to = @imid " +
            "ORDER BY a.sent DESC, a.id DESC LIMIT 1", new { imid });
        return r is null ? null : new SentEditInfo(DateTimeOffset.FromUnixTimeSeconds(r.Sent), r.Similarity);
    }

    private sealed class RevisitRowRaw
    {
        public long Decided { get; set; }
        public string Outcome { get; set; } = "";
        public long ModelCalls { get; set; }
    }

    private sealed class SentEditRaw
    {
        public long Sent { get; set; }
        public double Similarity { get; set; }
    }
}
