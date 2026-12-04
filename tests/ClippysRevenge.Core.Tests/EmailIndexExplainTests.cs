using Microsoft.Data.Sqlite;

namespace ClippysRevenge.Core.Tests;

public sealed class EmailIndexExplainTests : IDisposable
{
    private static readonly string FP = new('a', 64);
    private static readonly DateTimeOffset T0 = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "clippy-explain-" + Guid.NewGuid().ToString("N"));
    private readonly MailboxIndexes _indexes;

    public EmailIndexExplainTests()
    {
        _indexes = new MailboxIndexes(_dir, []);
    }

    public void Dispose()
    {
        _indexes.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private EmailIndex Ix => _indexes.For("");

    private static IndexedEmail Mail(string id, string folder, string? irt = null) => new()
    {
        EntryId = id, Folder = folder, EventTime = T0, InReplyTo = irt, InternetMessageId = "<" + id + "@x>",
    };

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
    public void AiDraftsForSource_returns_the_sources_drafts_oldest_first()
    {
        Ix.RecordAiDraft("D2", "S1", T0.AddHours(2), FP, T0, T0);
        Ix.RecordAiDraft("D1", "S1", T0.AddHours(1), FP, T0, T0);
        Ix.RecordAiDraft("D9", "S2", T0, FP, T0, T0);
        Ix.SetAiDraftState("D1", AiDraftState.Replaced, null, 0, T0);

        var rows = Ix.AiDraftsForSource("S1");

        Assert.Equal(["D1", "D2"], rows.Select(r => r.DraftEntryId).ToArray());
        Assert.Equal([AiDraftState.Replaced, AiDraftState.Open], rows.Select(r => r.State).ToArray());
        Assert.Empty(Ix.AiDraftsForSource("none"));
        Assert.Throws<ArgumentException>(() => Ix.AiDraftsForSource(""));
    }

    [Fact]
    public void RevisitsForDraft_returns_the_rows_in_decided_order()
    {
        Ix.AddRevisit("D1", T0.AddMinutes(2), AiRevisitOutcome.Replace, 2);
        Ix.AddRevisit("D1", T0.AddMinutes(1), AiRevisitOutcome.Keep, 1);
        Ix.AddRevisit("D1", T0.AddMinutes(3), AiRevisitOutcome.Failed, 0);
        Ix.AddRevisit("D2", T0, AiRevisitOutcome.Remove, 5);

        var rows = Ix.RevisitsForDraft("D1");

        Assert.Equal(["keep", "replace", "failed"], rows.Select(r => r.Outcome).ToArray());
        Assert.Equal([1, 2, 0], rows.Select(r => r.ModelCalls).ToArray());
        Assert.Equal(T0.AddMinutes(1), rows[0].Decided);
        Assert.Throws<ArgumentException>(() => Ix.RevisitsForDraft(""));
    }

    [Fact]
    public void SentEditFor_finds_the_newest_edit_of_a_reply()
    {
        Ix.UpsertBatch([Mail("S1", "Sent Items", "<a@x>"), Mail("S2", "Sent Items", "<a@x>"), Mail("S3", "Sent Items", "<b@x>")]);

        Assert.Null(Ix.SentEditFor("<a@x>"));

        RawEdit("S1", T0.AddHours(1), 0.72);
        var one = Ix.SentEditFor("<a@x>");
        Assert.Equal(new SentEditInfo(T0.AddHours(1), 0.72), one);

        RawEdit("S2", T0.AddHours(2), 0.5);
        Assert.Equal(new SentEditInfo(T0.AddHours(2), 0.5), Ix.SentEditFor("<a@x>"));

        Assert.Null(Ix.SentEditFor(null));
        Assert.Null(Ix.SentEditFor("  "));
        Assert.Null(Ix.SentEditFor("<b@x>"));
        Assert.Null(Ix.SentEditFor("<zz@x>"));
    }
}
