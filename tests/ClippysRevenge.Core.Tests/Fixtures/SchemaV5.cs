using Dapper;
using Microsoft.Data.Sqlite;

namespace ClippysRevenge.Core.Tests;

/// <summary>A frozen copy of the schema-5 DDL on top of <see cref="SchemaV4"/>, so later changes to EmailIndex can't change the migration fixture.</summary>
internal static class SchemaV5
{
    public const string Step5Ddl = """
        CREATE TABLE ai_draft_texts (
          draft_entry_id TEXT PRIMARY KEY,
          mailbox TEXT NOT NULL,
          source_imid TEXT NOT NULL,
          created INTEGER NOT NULL,
          text TEXT NOT NULL,
          state TEXT NOT NULL,
          updated INTEGER NOT NULL);
        CREATE INDEX ix_ai_draft_texts_imid ON ai_draft_texts(source_imid, state);
        CREATE TABLE ai_edits (
          id INTEGER PRIMARY KEY,
          sent_entry_id TEXT NOT NULL UNIQUE,
          sent INTEGER NOT NULL,
          similarity REAL NOT NULL,
          draft_chars INTEGER NOT NULL, sent_chars INTEGER NOT NULL,
          draft_text TEXT, sent_text TEXT);
        CREATE INDEX ix_ai_edits_sent ON ai_edits(sent);
        """;

    public static void Create(string dbPath)
    {
        SchemaV4.Create(dbPath);
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        c.Open();
        using var tx = c.BeginTransaction();
        c.Execute(Step5Ddl, transaction: tx);
        c.Execute("INSERT INTO ai_edits (sent_entry_id, sent, similarity, draft_chars, sent_chars, draft_text, sent_text) VALUES ('SENT1', 1763000990, 0.5, 10, 12, NULL, NULL)",
            transaction: tx);
        c.Execute("UPDATE meta SET value='5' WHERE key='schema_version'", transaction: tx);
        tx.Commit();
        c.Execute("PRAGMA wal_checkpoint(TRUNCATE)");
    }
}
