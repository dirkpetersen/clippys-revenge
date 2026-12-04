using System.Text.Json;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;

namespace ClippysRevenge.Core.Tests;

public sealed class DraftExplainTests : IDisposable
{
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly string FP = new('a', 64);
    private const string Shared = "shared@example.org";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "clippy-explain2-" + Guid.NewGuid().ToString("N"));
    private readonly MailboxIndexes _indexes;
    private readonly Settings _settings = new();
    private readonly DraftExplain _sut;

    public DraftExplainTests()
    {
        _indexes = new MailboxIndexes(_dir, [Shared]);
        var ai = _settings.AiDrafting;
        ai.ConsentedAtUtc = Now.AddDays(-10);
        ai.EnabledAtUtc = Now.AddDays(-10);
        ai.Enabled = true;
        ai.MaxAgeDays = 2;
        ai.MinConfidence = 0.6;
        ai.DailyCap = 30;
        _settings.SharedMailboxes = [new SharedMailbox { Smtp = Shared, Enabled = true, AiDrafts = true }];
        _indexes.For("").SetMeta("mailbox_smtp", "me@example.org");
        _sut = new DraftExplain(_indexes, () => _settings, TimeZoneInfo.Utc, new FixedTime(Now));
    }

    public void Dispose()
    {
        _indexes.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private EmailIndex Ix(string mailbox = "") => _indexes.For(mailbox);

    private void Put(string id, string mailbox = "", string folder = "Inbox", DateTimeOffset? at = null,
        string sender = "sender-marker@example.org", string? imid = null, string to = "me@example.org")
    {
        Ix(mailbox).UpsertBatch([new IndexedEmail
        {
            EntryId = id, Folder = folder, Subject = "SUBJECT-MARKER", SenderName = "Sender Marker", SenderEmail = sender,
            To = to, Body = "BODY-MARKER", ConversationTopic = "Topic-" + id,
            InternetMessageId = imid ?? "<" + id + "@x>", EventTime = at ?? Now.AddHours(-1),
        }]);
    }

    private void Decide(string id, AiOutcome outcome, string mailbox = "", string? rule = null, int calls = 1, int attempts = 0,
        double? confidence = 0.8)
    {
        Ix(mailbox).UpsertDecision(new AiDecision(id, "<" + id + "@x>", null, new DateTimeOffset(2026, 12, 3, 9, 14, 5, TimeSpan.Zero),
            outcome, rule, calls, attempts, confidence));
    }

    private void Track(string draftId, string sourceId, DateTimeOffset created, AiDraftState? state = null, string mailbox = "")
    {
        Ix(mailbox).RecordAiDraft(draftId, sourceId, created, FP, created, created);
        if (state is { } s && s != AiDraftState.Open) Ix(mailbox).SetAiDraftState(draftId, s, null, 0, created);
    }

    private void NullRule(string id)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = MailboxIndexes.PathFor(_dir, ""), Pooling = false }.ToString();
        using var conn = new SqliteConnection(cs);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE ai_decisions SET rule = NULL WHERE source_entry_id = @e";
        cmd.Parameters.AddWithValue("@e", id);
        cmd.ExecuteNonQuery();
    }

    private void RawEdit(string sentEntryId, DateTimeOffset sent, double similarity)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = MailboxIndexes.PathFor(_dir, ""), Pooling = false }.ToString();
        using var conn = new SqliteConnection(cs);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO ai_edits (sent_entry_id, sent, similarity, draft_chars, sent_chars) VALUES (@e, @s, @sim, 1, 1)";
        cmd.Parameters.AddWithValue("@e", sentEntryId);
        cmd.Parameters.AddWithValue("@s", sent.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("@sim", similarity);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Blank_and_unknown_ids_are_errors()
    {
        Assert.Equal(DraftExplainTexts.IdRequired, Assert.Throws<McpException>(() => _sut.Explain(null)).Message);
        Assert.Equal(DraftExplainTexts.IdRequired, Assert.Throws<McpException>(() => _sut.Explain("  ")).Message);
        Assert.Equal(DraftExplainTexts.NotFound, Assert.Throws<McpException>(() => _sut.Explain("nope")).Message);
    }

    [Fact]
    public void Constructor_rejects_nulls()
    {
        Assert.Throws<ArgumentNullException>(() => new DraftExplain(null!, () => _settings, TimeZoneInfo.Utc));
        Assert.Throws<ArgumentNullException>(() => new DraftExplain(_indexes, null!, TimeZoneInfo.Utc));
        Assert.Throws<ArgumentNullException>(() => new DraftExplain(_indexes, () => _settings, null!));
    }

    [Fact]
    public void Drafted_with_an_open_draft()
    {
        Put("A");
        Decide("A", AiOutcome.Drafted);
        Track("D1", "A", Now.AddMinutes(-40));

        var r = _sut.Explain(" A ");

        Assert.Equal("drafted", r.Status);
        Assert.Equal("Clippy drafted a reply on 2026-12-03 09:14. The draft is still in Drafts.", r.Explanation);
        Assert.Equal("2026-12-03T09:14:05+00:00", r.Decided);
        Assert.Equal(0.8, r.Confidence);
        Assert.Equal(1, r.ModelCalls);
        Assert.Equal(0, r.Attempts);
        Assert.Equal(0.6, r.MinConfidence);
        Assert.Null(r.Rule);
        Assert.Null(r.RuleText);
        Assert.True(r.AiDraftsOn);
        Assert.True(r.MailboxAiDraftsOn);
        Assert.Equal("", r.Mailbox);
        Assert.Equal("Inbox", r.Folder);
    }

    [Theory]
    [InlineData(AiDraftState.Replaced, " It was replaced by a newer draft when the thread moved on.")]
    [InlineData(AiDraftState.Removed, " It was moved to Deleted Items when the thread moved on.")]
    [InlineData(AiDraftState.Edited, " You edited it, so Clippy leaves it alone.")]
    [InlineData(AiDraftState.Replied, " You replied, so Clippy leaves it alone.")]
    [InlineData(AiDraftState.Gone, " It is no longer in Drafts (sent, moved or deleted).")]
    [InlineData(AiDraftState.Left, " Clippy stopped tracking it.")]
    public void Drafted_fates(AiDraftState state, string tail)
    {
        Put("A");
        Decide("A", AiOutcome.Drafted);
        Track("D1", "A", Now.AddMinutes(-40), state);

        Assert.Equal("Clippy drafted a reply on 2026-12-03 09:14." + tail, _sut.Explain("A").Explanation);
    }

    [Fact]
    public void Drafted_without_a_tracked_draft()
    {
        Put("A");
        Decide("A", AiOutcome.Drafted);

        var r = _sut.Explain("A");

        Assert.Equal("Clippy drafted a reply on 2026-12-03 09:14. Clippy doesn't track this draft (manual drafts and older drafts aren't tracked).",
            r.Explanation);
        Assert.Empty(r.Drafts);
    }

    [Fact]
    public void Two_drafts_take_the_fate_of_the_newer_one()
    {
        Put("A");
        Decide("A", AiOutcome.Drafted);
        Track("D1", "A", Now.AddHours(-3), AiDraftState.Replaced);
        Track("D2", "A", Now.AddHours(-2));
        Ix().AddRevisit("D1", Now.AddHours(-2), AiRevisitOutcome.Replace, 1);
        Ix().AddRevisit("D2", Now.AddHours(-1), AiRevisitOutcome.Keep, 2);

        var r = _sut.Explain("A");

        Assert.EndsWith("The draft is still in Drafts.", r.Explanation);
        Assert.Equal(["D1", "D2"], r.Drafts.Select(d => d.DraftId).ToArray());
        Assert.Equal(["replaced", "open"], r.Drafts.Select(d => d.State).ToArray());
        Assert.Equal("replace", Assert.Single(r.Drafts[0].Revisits).Outcome);
        var rv = Assert.Single(r.Drafts[1].Revisits);
        Assert.Equal(("keep", 2), (rv.Outcome, rv.ModelCalls));
    }

    [Fact]
    public void No_reply_row()
    {
        Put("A");
        Decide("A", AiOutcome.NoReply);

        var r = _sut.Explain("A");

        Assert.Equal("no_reply_needed", r.Status);
        Assert.Equal("Claude read it on 2026-12-03 09:14 and decided it needs no reply from you.", r.Explanation);
    }

    [Fact]
    public void Low_confidence_shows_confidence_and_minimum()
    {
        Put("A");
        Decide("A", AiOutcome.LowConfidence, confidence: 0.42);
        var r = _sut.Explain("A");
        Assert.Equal("low_confidence", r.Status);
        Assert.Contains("confidence 0.42 was below your minimum of 0.6", r.Explanation);
        Assert.StartsWith("Claude read it on 2026-12-03 09:14, but its confidence", r.Explanation);
        Assert.EndsWith("use \"Draft a reply to the selected email\" in the tray menu.", r.Explanation);

        Decide("A", AiOutcome.LowConfidence, confidence: null);
        var r2 = _sut.Explain("A");
        Assert.Contains("confidence ? was below", r2.Explanation);
        Assert.Null(r2.Confidence);
    }

    [Theory]
    [InlineData("self", "it is from your own address")]
    [InlineData("no_reply", "the sender is a no-reply or system address")]
    [InlineData("auto_subject", "the subject marks it as an automatic reply or a delivery notice")]
    [InlineData("excluded", "the sender is on your \"Never draft for\" list")]
    [InlineData("not_included", "the sender isn't on your \"Only draft for\" list")]
    [InlineData("not_direct", "you weren't in To or CC (\"Only when I'm in To or CC\" is on)")]
    [InlineData("replied", "you had already replied")]
    [InlineData("gone", "it could no longer be opened in Outlook")]
    [InlineData("not_note", "it isn't an ordinary email (a meeting request, receipt, encrypted mail or similar)")]
    [InlineData("list", "it came from a mailing list or bulk sender")]
    [InlineData("auto", "it was sent automatically by a system")]
    [InlineData("draft_exists", "your Drafts folder already had a reply to it")]
    [InlineData("revisited", "it arrived in a thread that already had a Clippy draft, so that draft was updated instead")]
    [InlineData("zz", "rule zz")]
    [InlineData(null, "an unknown rule")]
    public void Skipped_rules(string? rule, string text)
    {
        Put("A");
        Decide("A", AiOutcome.Skipped, rule: rule ?? "x", calls: 0, confidence: null);
        if (rule is null) NullRule("A");

        var r = _sut.Explain("A");

        Assert.Equal("skipped", r.Status);
        Assert.Equal($"Clippy skipped it on 2026-12-03 09:14 without asking Claude: {text}.", r.Explanation);
        Assert.Equal(rule, r.Rule);
        Assert.Equal(text, r.RuleText);
    }

    [Fact]
    public void Failed_retry_and_given_up()
    {
        Put("A");
        Decide("A", AiOutcome.Failed, attempts: 1, confidence: null);
        Assert.Equal("Drafting failed 1 time(s), last on 2026-12-03 09:14. Clippy tries again later (at most 3 attempts).",
            _sut.Explain("A").Explanation);

        Decide("A", AiOutcome.Failed, attempts: 3, confidence: null);
        var r = _sut.Explain("A");
        Assert.Equal("failed", r.Status);
        Assert.Equal("Drafting failed 3 times, last on 2026-12-03 09:14. Clippy has given up on this email.", r.Explanation);
        Assert.Equal(3, r.Attempts);
    }

    [Fact]
    public void Ai_drafts_off_without_enable_or_consent()
    {
        Put("A");
        _settings.AiDrafting.Enabled = false;
        var r = _sut.Explain("A");
        Assert.Equal("ai_drafts_off", r.Status);
        Assert.Equal(DraftExplainTexts.AiDraftsOff, r.Explanation);
        Assert.False(r.AiDraftsOn);

        _settings.AiDrafting.Enabled = true;
        _settings.AiDrafting.ConsentedAtUtc = null;
        Assert.Equal("ai_drafts_off", _sut.Explain("A").Status);
    }

    [Fact]
    public void Mailbox_off_for_a_shared_mailbox_without_ai_drafts()
    {
        Put("A", Shared);
        _settings.SharedMailboxes[0].AiDrafts = false;

        var r = _sut.Explain("A");

        Assert.Equal("mailbox_off", r.Status);
        Assert.Equal("AI drafts are off for this shared mailbox. Turn them on in Settings → AI drafts → Mailboxes.", r.Explanation);
        Assert.Equal(Shared, r.Mailbox);
        Assert.False(r.MailboxAiDraftsOn);
        Assert.True(r.AiDraftsOn);
    }

    [Fact]
    public void Not_in_inbox_names_the_folder()
    {
        Put("A", folder: "Inbox/Projects");
        var r = _sut.Explain("A");
        Assert.Equal("not_in_inbox", r.Status);
        Assert.Equal("Clippy drafts replies only to mail in the Inbox itself; this email is in Inbox/Projects.", r.Explanation);
    }

    [Fact]
    public void Too_old_before_the_cutoff()
    {
        _settings.AiDrafting.EnabledAtUtc = new DateTimeOffset(2026, 11, 20, 8, 30, 0, TimeSpan.Zero);
        Put("A", at: Now.AddDays(-3));
        var r = _sut.Explain("A");
        Assert.Equal("too_old", r.Status);
        Assert.Equal("Clippy only looks at mail from the last 2 days that arrived after AI drafts were turned on (2026-11-20 08:30); this email is older.",
            r.Explanation);

        _settings.AiDrafting.EnabledAtUtc = null;
        Assert.Contains("turned on (never)", _sut.Explain("A").Explanation);

        Put("B", at: Now.AddDays(-40));
        var old = _sut.Explain("B");
        Assert.EndsWith(" Clippy also forgets its decisions after 30 days.", old.Explanation);
        Assert.DoesNotContain("forgets", r.Explanation);
    }

    [Fact]
    public void Would_skip_for_an_index_rule()
    {
        Put("A", sender: "noreply@example.org");
        var r = _sut.Explain("A");
        Assert.Equal("would_skip", r.Status);
        Assert.Equal("no_reply", r.Rule);
        Assert.Equal("Clippy hasn't looked at it yet, and it would skip it: the sender is a no-reply or system address.", r.Explanation);
        Assert.Equal("the sender is a no-reply or system address", r.RuleText);

        Put("B", sender: "me@example.org");
        Assert.Equal("self", _sut.Explain("B").Rule);
    }

    [Fact]
    public void Not_yet_seen_for_an_ordinary_inbox_mail()
    {
        Put("A");
        var r = _sut.Explain("A");
        Assert.Equal("not_yet_seen", r.Status);
        Assert.Equal("Clippy hasn't looked at it yet. It checks new Inbox mail after each sync; the daily limit of 30 Claude calls or a pause can delay it.",
            r.Explanation);
        Assert.Null(r.Decided);
        Assert.Null(r.Confidence);
        Assert.Null(r.ModelCalls);
        Assert.Null(r.Attempts);
        Assert.Null(r.Rule);
    }

    [Fact]
    public void You_replied_uses_the_own_index_for_shared_mail()
    {
        Put("A");
        Assert.False(_sut.Explain("A").YouReplied);
        Ix().UpsertBatch([new IndexedEmail { EntryId = "R1", Folder = "Sent Items", EventTime = Now, InReplyTo = "<A@x>", InternetMessageId = "<r1@x>" }]);
        Assert.True(_sut.Explain("A").YouReplied);

        Put("B", Shared, imid: "<b@x>");
        Assert.False(_sut.Explain("B").YouReplied);
        Ix().UpsertBatch([new IndexedEmail { EntryId = "R2", Folder = "Sent Items", EventTime = Now, InReplyTo = "<b@x>", InternetMessageId = "<r2@x>" }]);
        Assert.True(_sut.Explain("B").YouReplied);
    }

    [Fact]
    public void Sent_comes_from_the_own_index_for_shared_mail()
    {
        Put("B", Shared, imid: "<b@x>");
        Ix().UpsertBatch([new IndexedEmail { EntryId = "R2", Folder = "Sent Items", EventTime = Now, InReplyTo = "<b@x>", InternetMessageId = "<r2@x>" }]);
        Assert.Null(_sut.Explain("B").Sent);

        RawEdit("R2", Now.AddMinutes(-5), 0.99);
        var s = _sut.Explain("B").Sent;
        Assert.NotNull(s);
        Assert.Equal("2026-12-03T11:55:00+00:00", s.Sent);
        Assert.Equal(0.99, s.Similarity);
        Assert.True(s.Unchanged);

        RawEdit("R3", Now.AddMinutes(-1), 0.5);
        Ix().UpsertBatch([new IndexedEmail { EntryId = "R3", Folder = "Sent Items", EventTime = Now, InReplyTo = "<b@x>", InternetMessageId = "<r3@x>" }]);
        Assert.False(_sut.Explain("B").Sent!.Unchanged);
    }

    [Fact]
    public void Json_has_every_key_and_no_mail_text()
    {
        Put("A");
        Decide("A", AiOutcome.Drafted);
        Track("D1", "A", Now.AddMinutes(-40));
        Ix().AddRevisit("D1", Now, AiRevisitOutcome.Keep, 1);
        Put("A2", sender: "noreply@example.org");

        foreach (var id in new[] { "A", "A2" })
        {
            var json = JsonSerializer.Serialize(_sut.Explain(id));
            using var doc = JsonDocument.Parse(json);
            var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
            string[] expected = ["id", "mailbox", "folder", "received", "status", "explanation", "decided", "rule", "rule_text",
                "confidence", "min_confidence", "model_calls", "attempts", "drafts", "you_replied", "sent",
                "ai_drafts_on", "mailbox_ai_drafts_on"];
            Assert.Equal(expected, keys);
            Assert.DoesNotContain("SUBJECT-MARKER", json);
            Assert.DoesNotContain("sender-marker", json);
            Assert.DoesNotContain("BODY-MARKER", json);
        }

        var full = JsonSerializer.Serialize(_sut.Explain("A"));
        Assert.Contains("\"draft_id\":\"D1\"", full);
        Assert.Contains("\"model_calls\":1", full);
        Assert.Contains("\"sent\":null", full);
    }
}

