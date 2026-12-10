# Tools reference

Clippy's Revenge gives Claude Code seventeen tools. You normally don't call them
yourself: you ask Claude in plain language and it picks the right tool. This page
lists every tool and its parameters, which is useful when you want to know what
Claude can and can't do.

| Tool | What it does |
|---|---|
| [`search_emails`](#search_emails) | Search the local index |
| [`get_message`](#get_message) | Read one email in full |
| [`get_attachment`](#get_attachment) | Save one attachment to disk |
| [`save_attachments`](#save_attachments) | Save attachments of all emails matching a search |
| [`attachment_link`](#attachment_link) | Make a one-time download link for one attachment, for WSL or another shell |
| [`upload_link`](#upload_link) | Make a one-time upload link, so a file from WSL or another computer can be attached to a draft |
| [`create_draft`](#create_draft) | Save a new email draft |
| [`reply_draft`](#reply_draft) | Save a reply draft |
| [`list_events`](#list_events) | List calendar events |
| [`find_free_times`](#find_free_times) | Suggest meeting times from free/busy |
| [`set_domain_time_zone`](#set_domain_time_zone) | Remember the time zone of an email domain outside your organization |
| [`create_meeting_draft`](#create_meeting_draft) | Save a meeting unsent in your calendar. Nothing is sent |
| [`index_status`](#index_status) | Show index and sync state |
| [`email_stats`](#email_stats) | Count mail by sender, domain, folder or time |
| [`query_index`](#query_index) | Run one read-only SELECT over the index and over Clippy's own AI records |
| [`explain_draft_decision`](#explain_draft_decision) | Say what AI drafting did with one email, and why |
| [`clippy_health`](#clippy_health) | Show how Clippy itself is doing |

There is no `send_meeting_invite` tool. Older versions had one; it was replaced by
`create_meeting_draft`, which never sends.

## What the tools can and can't do

- **Nothing is ever sent.** Clippy has no send function. Mail tools only
  **save drafts** in your Drafts folder, and the meeting tool only **saves a
  meeting unsent** in your calendar. You review and send both in Outlook.
- **Nothing is deleted.** No tool deletes or moves your mail. The only mail Clippy
  ever moves is an outdated AI draft of its own, and that is not a tool: see
  [Outdated drafts](ai-drafts.md#outdated-drafts).
- **Read-only tools.** `search_emails`, `get_message`, `index_status`,
  `email_stats`, `query_index`, `explain_draft_decision`, `clippy_health`,
  `list_events` and `find_free_times` change nothing.
  `get_attachment` and `save_attachments` write files to disk, only inside the
  [allowed folders](security.md#file-access). `attachment_link` also creates a file,
  but only a short-lived private copy for a [download link](#attachment_link).
  `upload_link` lets the shell put one file into `uploads` inside the attachment
  folder, for [attaching it to a draft](#upload_link).
  `create_draft`, `reply_draft` and
  `create_meeting_draft` create items in Outlook. `set_domain_time_zone` only
  writes one row to Clippy's own index (a domain and a zone), nothing in Outlook.
- **Which tools need Outlook running.** `search_emails`, `email_stats`,
  `query_index`, `index_status` and `explain_draft_decision` use the local index and
  work while Outlook is busy or closed. `clippy_health` makes no Outlook call at all. `get_message` falls back to Outlook for mail that isn't indexed.
  Attachments, drafts, `list_events`, `find_free_times`, `create_meeting_draft` and
  `set_domain_time_zone` (it checks which domain is yours) always need Outlook.

## Common conventions

- **`mailbox`**: empty means your own mailbox. An SMTP address means that
  [shared mailbox](indexing.md#shared-mailboxes), which must be enabled in the
  tray. Search tools (`search_emails`, `email_stats`, `query_index`,
  `save_attachments`) also accept `all`. Tools that take an `id` find the mailbox
  from the id.
- **Dates**: ISO date (`2026-03-01`) or date-time (`2026-03-01T14:30`), in local
  time. A space may replace the `T`, seconds are optional, and a date-time ending
  in `Z`, `+hh:mm` or `-hh:mm` is honored. A date-only end date includes the whole
  day.
- **Numbers out of range**: `limit`, `offset`, `top`, `max_rows`, `days_ahead` and
  `max_suggestions` are moved into their range without an error. `days`
  (`list_events`), `duration_minutes`, `earliest_hour` and `latest_hour` give an
  error instead.
- **Recipients**: `"Last, First <address>; other-address"`. Separate
  people with `;`, never `,`, because names are often written "Last, First".
- **File paths**: every path must be inside an allowed folder. See
  [file access](security.md#file-access). Relative paths resolve under the
  attachment folder (see [Settings](settings.md)). A refused path returns an error
  that names the allowed folders, and is recorded in [Activity](activity.md).
- **Errors**: tools return a message that tells Claude what to fix. The most
  common ones are in [Errors Claude may see](#errors-claude-may-see).

## Reading mail

### search_emails

Searches the local index. It is fast and works while Outlook is busy. All filters
are optional and combine with AND. Results are newest first. Only synced mail is
indexed; use [`index_status`](#index_status) to check coverage.

| Parameter | Type | Description |
|---|---|---|
| `query` | string | Free text over subject, body, sender, recipients and attachment file names. Words are ANDed. Use `OR` between words for alternatives, `"quotes"` for a phrase, and a trailing `*` for a prefix. |
| `sender` | string | Substring of the sender's name or email address |
| `recipient` | string | Substring of To or CC. Also accepts a list like `Name <address>; other-address`, which matches mail involving any of them |
| `subject` | string | Substring of the subject |
| `date_from` | string | Earliest date, inclusive |
| `date_to` | string | Latest date, inclusive |
| `folder` | string | `inbox`, `sent` (or `sent items`), or another indexed folder path such as `Inbox\Projects` (not case-sensitive, `/` works as well as `\`). Subfolders are not included. Empty means all folders |
| `has_attachment` | bool | true: only mail with real (non-inline) attachments; false: only mail without |
| `attachment_name` | string | Substring of any attachment file name (inline images included) |
| `attachment_ext` | string | Exact attachment extension, with or without the dot (`pdf` or `.pdf`) |
| `unread` | bool | true: only unread; false: only read |
| `mailbox` | string | Empty, a shared mailbox address, or `all` |
| `limit` | int | Maximum results, 1 to 200 (default 50) |
| `offset` | int | Results to skip, for paging (default 0) |

The text filters (`sender`, `recipient`, `subject`, `attachment_name`) ignore
upper and lower case. A blank text filter means no filter. A `recipient` that
contains `;` or `<` is read as a list of people (up to 50 of them are used).
Outlook's default folders keep their English names in the index (`Inbox`,
`Sent Items`, `Drafts`, `Deleted Items`), also when Outlook shows them in another
language.

**Teams chats.** With the [Teams integration](teams.md), chat messages are indexed
in the `Teams` folder: `folder="Teams"` searches only chats, an empty `folder`
searches chats and email together. Each chat email is sent from your own address, so
`sender` doesn't find the chat author. Use `subject` (the subject is
`<sender> [Teams]`, or `<chat name> - <sender> [Teams]` for copied history) or
`query`.

Each result has `id`, `mailbox`, `folder`, `date` (local time), `from`,
`sender_email`, `to`, `subject`, `has_attachments`, `attachments[]` (`position`,
`filename`, `size`, `inline`) and `snippet`. With `query`, the snippet shows the matching
words between `**`; otherwise it is the start of the body. Pass a result's `id` to
`get_message` to read the body.

Errors: a date that can't be read gives `date_from "<text>" is not a valid date. Use
an ISO date like 2026-03-01 or a date-time like 2026-03-01T14:30 (local time).`

??? example "Example request"
    "Find unread mail from accounting with a PDF attached since 1 March."

    Claude calls `search_emails` with `sender="accounting"`, `unread=true`,
    `attachment_ext="pdf"`, `date_from="2026-03-01"`.

??? example "Example request: Teams chats"
    "What did Alex say about the budget in Teams this week?"

    Claude calls `search_emails` with `folder="Teams"`, `subject="Alex"`,
    `query="budget"` and `date_from` set to Monday.

### get_message

Returns one email in full: headers, complete body and attachment list. It reads
the index first. If the email isn't indexed yet, it reads it live from Outlook,
which needs Outlook to be running.

| Parameter | Type | Description |
|---|---|---|
| `id` | string, required | The id of an email, as returned by `search_emails` |

The result has `id`, `mailbox`, `folder`, `date`, `from`, `sender_email`, `to`, `cc`,
`subject`, `unread`, `has_attachments`, `attachments[]`, `internet_message_id`,
`body` and `source` (`index` or `outlook`). A very long email is stored cut at
2,000,000 characters and ends with the line `[Clippy indexed only the first
2,000,000 characters of this email.]`. If Outlook has to be asked and isn't running,
the error is `Outlook is not running. Ask the user to start Outlook (tray → Start
Outlook) and try again.`

### index_status

Shows the state of the local index: per-mailbox counts, oldest and newest indexed
mail, last sync and whether the first backfill is complete. It also says whether
Outlook is running and what Clippy is doing right now. Use it to explain why a
search found nothing, or to check indexing progress.

| Parameter | Type | Description |
|---|---|---|
| `mailbox` | string | Optional shared mailbox address. Empty means all configured mailboxes |

The result has `state` (what Clippy is doing: `Idle`, `Serving`, `Drafting`,
`Paused`, `Purging`, `Syncing`, `Backfilling`, `OutlookUnavailable` or `Error`),
`progress` (text such as `Inbox (2025-11 → now) 1240/8000`, or null when there is
nothing to report),
`outlook_running` (true, false, or null before the first attempt) and `mailboxes[]`.
Each mailbox has `mailbox`, `total_emails`, `folders` (count per folder),
`oldest`, `newest`, `db_size_bytes`, `last_sync` and `backfill_complete`.

### email_stats

Counts emails in the local index, grouped, in one call. Use it for questions such
as "top 10 people who emailed me last year" or "how much mail do I get per month".
It returns **counts and names only, never mail text**. It is read-only and fast,
because the counting runs inside the index.

All the filters of [`search_emails`](#search_emails) work here (`query`, `sender`,
`recipient`, `subject`, `date_from`, `date_to`, `folder`, `has_attachment`,
`attachment_name`, `attachment_ext`, `unread`, `mailbox`), with the same meaning.
There is no `limit` or `offset`.

| Parameter | Type | Description |
|---|---|---|
| `group_by` | string, required | What to group by. See the table below |
| `top` | int | Number of groups to return, 1 to 200 (default 10) |
| `order` | string | `count`: largest groups first (default). `key`: by key, chronological for `month`, `week` and `hour`, Mon to Sun for `weekday` |
| `include_cc` | bool | For `recipient` and `recipient_domain`: also count CC addresses (default true) |
| `mailbox` | string | Empty, a shared mailbox address, or `all` |

**`group_by` values**

| Value | Key |
|---|---|
| `sender` | The sender's email address, lower case. `name` is the display name in the newest email of the group |
| `sender_domain` | The part of the sender address after the `@` |
| `recipient` | Each To address, plus each CC address when `include_cc` is true. An address counts once per email. `name` is the display name seen in the newest email |
| `recipient_domain` | The same, by domain. A domain counts once per email |
| `folder` | The folder path |
| `month` | `yyyy-MM` |
| `week` | ISO week, `yyyy-Www` |
| `weekday` | `Mon` to `Sun` |
| `hour` | `00` to `23` |

`month`, `week`, `weekday` and `hour` use your Windows time zone. `(unknown)` is
the group for senders with no valid address. Recipients with no valid address are
skipped, so `recipient` and `recipient_domain` have no `(unknown)` group. Any other `group_by` value returns an error that lists the
valid ones.

In the `Teams` folder ([Teams integration](teams.md)) every email is from your own
address, so `group_by="sender"` gives one group. Use `folder`, `month`, `week`,
`weekday` or `hour` there, for example "how many Teams messages per week".

The result is `group_by`, `mailbox`, `total` (matching emails, not recipient
entries), `distinct` (number of groups), `truncated` (true when there are more
groups than `top`) and `rows`. Each row has `key`, `count`, `first` and `last` (the
dates of the oldest and newest email in the group, local time with offset), and
`name` for `sender` and `recipient`.

With `mailbox="all"`, the counts of every enabled mailbox are added together by
key. An email that is in two mailboxes counts twice.

??? example "Example requests"
    "Who emailed me most in the last year? Top 10 with counts."

    Claude calls `email_stats` with `group_by="sender"`, `folder="inbox"`,
    `date_from` one year ago.

    "How much mail do I get per month?" is `group_by="month"`, `order="key"`.
    "Who do I write to most?" is `group_by="recipient"`, `folder="sent"`.
    "Which companies send me the most mail?" is `group_by="sender_domain"`.

For joins, snippets or any other question that grouping can't answer, use
[`query_index`](#query_index).

### query_index

Runs **one read-only SQLite `SELECT`** over the local email index. Use it for
questions the other tools can't answer in one call: joins, custom grouping and
full-text search with snippets. For plain counts, [`email_stats`](#email_stats) is
simpler. It works while Outlook is busy or closed, and only synced mail is indexed.

| Parameter | Type | Description |
|---|---|---|
| `sql` | string, required | One `SELECT` (`WITH` and `VALUES` also work). Write values into the SQL; `?` parameters are not supported |
| `mailbox` | string | Empty, a shared mailbox address, or `all` |
| `max_rows` | int | Maximum rows returned, 1 to 1000 (default 200) |

**Views.** The query sees exactly nine views. The first three hold the same data that
`search_emails` and `get_message` return. The six `clippy_*` views (since 0.1.5) are
Clippy's own AI drafting records, [described below](#the-clippy_-views).

| View | Columns |
|---|---|
| `mail` | `id` (the id that `get_message` takes), `doc` (join key), `mailbox` (empty for your own), `folder`, `date` (local time, `yyyy-MM-ddTHH:mm:ss`), `unix_time` (UTC seconds), `sender_name`, `sender_email`, `to_addrs`, `cc_addrs` (`Name <email>; ...`), `subject`, `topic` (conversation topic), `body` (plain text), `unread` (0 or 1), `has_attachments` (0 or 1, not counting inline images), `attachment_names` (one file name per line) |
| `mail_fts` | The full-text index: `mail_fts` (use it with `MATCH`, `snippet()`, `highlight()`), `rank`, `doc`, `subject`, `body`, `sender_name`, `sender_email`, `to_addrs`, `cc_addrs`, `attachment_names`. Join to `mail` on `doc` |
| `mail_attachments` | `doc`, `position`, `filename`, `size`, `is_inline` (0 or 1). Only file names are indexed, never attachment content |

For full-text search, filter with `WHERE mail_fts MATCH '...'` (FTS5 syntax: words
are ANDed, `OR`, `NOT`, `"a phrase"`, `prefix*`, `column:word`) and sort with
`ORDER BY rank` (best first). `snippet(mail_fts, n, ...)` and
`highlight(mail_fts, n, ...)` take a column number: 0 subject, 1 body, 2 sender
name, 3 sender email, 4 To, 5 CC, 6 attachment names. `bm25(mail_fts)` also works.

#### The clippy_ views

Since 0.1.5, `query_index` can also read six views with **Clippy's own records** of
what AI drafting did. They hold numbers, times, states and outcomes only, never mail
text, draft text, subjects, senders or what Claude answered. Times are local text like
`mail.date`, and the `*_unix` columns hold UTC seconds for filters. `id`, `draft_id`
and `sent_id` are Outlook ids of emails, like `mail.id`, so you can join them to `mail`
or give them to `get_message`.

| View | Columns |
|---|---|
| `clippy_decisions` | One row per email AI drafting looked at in the last 30 days: `id` (joins to `mail.id`), `decided`, `decided_unix`, `outcome` (`drafted`, `no_reply`, `low_confidence`, `skipped`, `failed`), `rule` (why it was skipped, only for `skipped`), `confidence`, `model_calls`, `attempts`, `draft_id` (the saved draft, or null), `draft_created` |
| `clippy_drafts` | The drafts Clippy tracks: `draft_id`, `id` (the email it answers), `created`, `created_unix`, `state` (`open`, `replaced`, `removed` = moved to Deleted Items, `edited`, `replied`, `gone`, `left`), `attempts`, `checked` (the newest message of the thread Clippy has considered), `updated` |
| `clippy_revisits` | Each re-check of a tracked draft after a newer message: `draft_id`, `decided`, `decided_unix`, `outcome` (`keep`, `replace`, `remove`, `low_confidence`, `failed`), `model_calls` |
| `clippy_calls` | One row per Claude call in the last 30 days: `at`, `unix_time`, `kind` (`draft`, `manual`, `revisit`, `rescan`, `style`), `backend` (`api`, `cli`), `outcome` (`ok`, `failed`), `input`, `output`, `cache_read`, `cache_creation` (null when Claude gave no numbers) |
| `clippy_edits` | How much you changed Clippy's drafts before sending: `sent_id` (the sent reply), `sent`, `sent_unix`, `similarity` (0 to 1), `draft_chars`, `sent_chars`, `unchanged` (1 when `similarity` is at least 0.98) |
| `clippy_zones` | The time zone Clippy uses per email domain: `domain`, `zone_id`, `source` (`headers` = learned, `user` = set with `set_domain_time_zone`), `samples`, `updated` |

`clippy_calls`, `clippy_edits` and `clippy_zones` have rows only for your own mailbox.
For one email in plain words, use [`explain_draft_decision`](#explain_draft_decision)
instead.

??? example "Example queries on the clippy_ views"
    What AI drafting did per day:

    ```sql
    SELECT substr(decided,1,10) AS day, outcome, count(*) AS n
    FROM clippy_decisions GROUP BY day, outcome ORDER BY day DESC LIMIT 50
    ```

    Tokens per day, and how much came from the prompt cache:

    ```sql
    SELECT substr(at,1,10) AS day, count(*) AS calls, sum(input) AS input,
           sum(cache_read) AS cache_read, sum(output) AS output
    FROM clippy_calls GROUP BY day ORDER BY day DESC LIMIT 14
    ```

    Emails Clippy skipped, with the rule and the subject:

    ```sql
    SELECT m.date, m.subject, d.rule
    FROM clippy_decisions d JOIN mail m ON m.id = d.id
    WHERE d.outcome = 'skipped' ORDER BY d.decided_unix DESC LIMIT 20
    ```

    Drafts you edited before sending, most changed first:

    ```sql
    SELECT sent, round(similarity,2) AS similarity, draft_chars, sent_chars
    FROM clippy_edits WHERE unchanged = 0 ORDER BY similarity LIMIT 20
    ```

**Limits**

- One statement only. `PRAGMA`, `ATTACH`, every write and every other table are
  refused, with an error that names what was not allowed.
- 10 seconds in total, at most 1000 rows (`max_rows`), at most 100 columns, long
  text cells cut at 2,000 characters, and about 1,000,000 characters of results in
  total. The SQL itself may be at most 20,000 characters. On a large mailbox add a
  `LIMIT` and a date or folder filter.
- With `mailbox="all"` each mailbox is queried separately and the rows are joined
  with a leading `mailbox` column. Counts and other aggregates are therefore
  **per mailbox**; use `email_stats` for counts merged across mailboxes.

The result has `columns`, `rows` (numbers stay numbers, empty values are `null`),
`row_count`, `truncated`, `truncated_cells` (how many cells were cut) and
`elapsed_ms`. When it stops early it also gives `truncated_reason`: `max_rows` (the
row limit was reached) or `size` (the next row would pass the total size limit).

??? example "Example queries"
    Top senders in your Inbox in the last year:

    ```sql
    SELECT sender_email, count(*) AS n FROM mail
    WHERE folder = 'Inbox' AND unix_time >= strftime('%s','now','-1 year')
    GROUP BY sender_email ORDER BY n DESC LIMIT 10
    ```

    Mail per month:

    ```sql
    SELECT substr(date,1,7) AS month, count(*) AS n FROM mail
    GROUP BY month ORDER BY month
    ```

    Full-text search with snippets:

    ```sql
    SELECT m.id, m.date, m.subject,
           snippet(mail_fts, 1, '**', '**', '…', 12) AS hit
    FROM mail_fts JOIN mail m ON m.doc = mail_fts.doc
    WHERE mail_fts MATCH 'budget AND 2026' ORDER BY rank LIMIT 20
    ```

    PDF attachments by sender:

    ```sql
    SELECT m.sender_email, count(*) AS n
    FROM mail_attachments a JOIN mail m ON m.doc = a.doc
    WHERE lower(a.filename) LIKE '%.pdf' GROUP BY 1 ORDER BY n DESC LIMIT 20
    ```

!!! note "Read-only, by several layers"
    The query runs on a read-only connection to the index with writing switched
    off, and every table and column access is checked. Only the nine views above
    can be read, not sync state, settings, draft texts or anything else in the database. See
    [Security](security.md#statistics-and-sql-queries).

The main `query_index` errors:

| Situation | Message (shortened) |
|---|---|
| Empty `sql` | `sql is required: one SELECT over the views mail, mail_fts, mail_attachments and the clippy_* views.` |
| Over 20,000 characters | `sql is longer than 20,000 characters. Shorten the query.` |
| More than one statement | `query_index runs exactly one SELECT statement. Remove everything after the first statement.` |
| A write, `PRAGMA`, `ATTACH`, another table or column | `query_index only reads the views mail, mail_fts, mail_attachments and the clippy_* views with one SELECT. Not allowed here: <what>.` |
| `?` parameters | `query_index takes no parameters; write the values into the SQL.` |
| More than 100 columns | `query_index returns at most 100 columns.` |
| Longer than 10 seconds | `The query ran longer than 10 seconds and was stopped. Add a date range, a folder or a LIMIT, or use email_stats for counts.` |
| Query needs too much memory | `The query needs too much memory. Simplify it: fewer nested WITH clauses, fewer or shorter computed columns.` |
| A value over 16 MB | `A value in the query is too large (more than 16 MB).` |
| SQL syntax or other SQLite error | `SQL error: <SQLite's message>. query_index reads the views mail, mail_fts, mail_attachments and the clippy_* views (see the tool description).` |
| Index not ready (not indexed yet, being rebuilt) | `The index for <mailbox> isn't available right now. Check index_status.` |

`email_stats` errors: `group_by must be one of sender, sender_domain, recipient,
recipient_domain, folder, month, week, weekday, hour.` and `order must be count or
key.`

## Clippy itself

Two tools answer questions about Clippy, not about your mail. Both are read-only, make
no Outlook call and no Claude call, and never return mail text, subjects, senders,
draft text or anything Claude wrote. They are new in 0.1.5.

### explain_draft_decision

Explains what Clippy's automatic [AI drafting](ai-drafts.md) did with one email and
why. Use it for "why didn't Clippy draft a reply to this?". It reads only Clippy's
local records and the current settings, so it also works while Outlook is closed. For
many emails at once, query the `clippy_decisions` and `clippy_drafts` views with
[`query_index`](#query_index).

| Parameter | Type | Description |
|---|---|---|
| `id` | string, required | The id of the email (from `search_emails`, or `mail.id` or `clippy_decisions.id` from `query_index`) |

The `status` in the result is one of:

| Status | Meaning |
|---|---|
| `drafted` | Clippy saved a reply draft, and says what happened to it since: still in Drafts, replaced by a newer one, moved to Deleted Items, edited by you, replied, gone, or no longer tracked |
| `no_reply_needed` | Claude read the email and decided it needs no reply from you |
| `low_confidence` | Claude's confidence was below your minimum, so no draft was saved. The text says how to draft it anyway |
| `skipped` | A rule skipped it without asking Claude, in plain words (your own address, a no-reply sender, an automatic reply, your "Never draft for" list, a mailing list, and so on) |
| `failed` | Drafting failed, how many times, and whether Clippy will try again (at most 3 attempts) |
| `ai_drafts_off` | AI drafts are off, or have no consent |
| `mailbox_off` | AI drafts are off for this shared mailbox |
| `not_in_inbox` | Clippy drafts only for mail in the Inbox itself |
| `too_old` | Older than the "last days" window, or it arrived before AI drafts were turned on |
| `would_skip` | Clippy hasn't looked at it yet, and it would skip it, with the rule |
| `not_yet_seen` | Clippy hasn't looked at it yet. It checks new Inbox mail after each sync, and the daily limit or a pause can delay it |

The result also has `explanation` (one or two sentences, for example `Clippy drafted a
reply on 2026-12-03 09:14. The draft is still in Drafts.`), `mailbox`, `folder`,
`received`, `decided`, `rule` and `rule_text`, `confidence` and `min_confidence`,
`model_calls`, `attempts`, `drafts` (each draft with its `state` and re-checks),
`you_replied`, `sent` (when you sent a reply that Clippy matched to its draft: the
send time, `similarity` and `unchanged`), `ai_drafts_on` and `mailbox_ai_drafts_on`.
Properties Clippy doesn't know are `null`.

??? example "Example"
    Ask Claude: "Why didn't Clippy draft a reply to the email from Pat Example about
    the budget?" Claude finds the email with `search_emails` and calls
    `explain_draft_decision`. The answer might be `Clippy skipped it on 2026-12-03
    09:14 without asking Claude: it came from a mailing list or bulk sender.`

Errors: `id is required: the id of an email from search_emails.` and `No indexed email
has this id. Use an id from search_emails or query_index (mail.id).`

### clippy_health

Shows how Clippy itself is doing, so Claude can answer "is Clippy OK?", "why no drafts
today?" or "what did the cache save?". It takes no parameters. The result is a
snapshot:

| Part | What it holds |
|---|---|
| `version`, `started`, `uptime` | For example `0.1.5 (abc1234)` and `0.02:15:07` |
| `outlook` | `unknown`, `available`, `unavailable` or `not_responding`: the last state Clippy saw, with no new Outlook call. `outlook_calls_24h` says how many Outlook calls took 5 seconds or more (`slow`) and how many times Outlook was reported as not responding in the last 24 hours |
| `sync` | The last sync cycle and, per mailbox and folder, emails indexed, last sync, whether the first backfill is complete, and the last error as an exception type name such as `NullReferenceException`, never its text |
| `ai_drafts` | Whether AI drafts are on and consented, the backend setting, which source the last draft used, and the result of the last automatic drafting pass (drafted, updated, no reply, skipped, failed, Claude calls, duration) |
| `ai_usage` | Claude calls and tokens `today` and in the `last_7_days`, split by backend (`api` or `cli`) and by kind, with `cache_read`, `cache_creation` and `calls_with_cache_read` (see [prompt caching](ai-drafts.md#prompt-caching)) |
| `log_24h` | How many warnings and errors Clippy logged in the last 24 hours, by category, and the 10 newest entries (time, level, category and a short scrubbed message). `complete` is false when older entries were dropped, so the counts are a minimum |

A part that can't be read has an `error` field with an exception type name, and the
rest of the result is still returned. Without the email index, `sync` and `ai_drafts`
are `null`.

??? example "Example"
    Ask Claude: "Is Clippy working, and did the prompt cache save anything this
    week?" Claude calls `clippy_health` and reads `ai_usage.last_7_days`: when
    `calls_with_cache_read` is above 0 and `cache_read` has tokens, the cache is
    being used.

## Attachments

Attachments are saved with a live call to Outlook, so Outlook must be running.
Files are never overwritten: a duplicate name becomes `name (2).ext`.

### get_attachment

Saves one attachment of an email on your Windows PC and returns its Windows path,
file name, size and a `note`: `Saved on the user's Windows PC. If you can't open this
path (WSL, container or sandbox, another computer), call attachment_link with the same
id and filename instead.` When Claude Code runs in WSL, a sandbox or on another
computer, it uses [`attachment_link`](#attachment_link) instead.

| Parameter | Type | Description |
|---|---|---|
| `id` | string, required | The id of an email, from `search_emails` |
| `filename` | string | File name of the attachment (whole name, case-insensitive) |
| `position` | int | 1-based position in the email's attachment list |
| `save_dir` | string | Folder to save into. Empty means the attachment folder. Relative paths go under it. Must be inside an allowed folder |

If you pass neither `filename` nor `position`, Clippy takes the only attachment, or
the only real (non-inline) one when the rest are inline images. Otherwise the error
lists the attachments (for example `This email has 3 attachments. Pass filename or
position to choose one: 1 "report.pdf", 2 "notes.docx", 3 "image001.png" (inline).`)
so Claude can choose; the list shows at most 20. If you pass both, they must agree.
If two attachments have the same name, pass `position`. Inline attachments can be
fetched by name or position. The returned `filename` is the attachment's original
name; the saved file may be called `name (2).ext`, and characters Windows doesn't
allow in file names become `_`.

An attached email that has no file name is listed as `<subject>.msg` (or
`(no name).msg`); any other attachment without a name is listed as
`attachment-<n>`. Names recorded in the index by older versions, without the
`.msg`, still match in `get_attachment`, `save_attachments` and `attachment_link`.

### save_attachments

Finds emails with the same filters as `search_emails` and saves their attachments
into one folder on your Windows PC. `attachment_name` and `attachment_ext` also choose which
attachments are saved. Inline images are skipped unless `include_inline` is true.
Returns `saved[]`, `failed[]`, `count` (number saved) and a `note`. Each `saved` entry has `id`, `mailbox`, `position`,
`filename`, `path` and `size`; each `failed` entry has `id`, `mailbox`, `position`,
`filename` and `error`. One failure doesn't stop the rest, except when Outlook
closes or stops responding: then every attachment not yet saved is listed in
`failed` with that error. Emails are saved newest first. The `note` is one of:

- `No emails matched the filters.`
- `<n> email(s) matched, but none had attachments to save. Inline attachments are
  skipped unless include_inline is true.`
- when files were saved, the same Windows-path note as `get_attachment`: `Saved on
  the user's Windows PC. If you can't open this path (WSL, container or sandbox,
  another computer), call attachment_link with the same id and filename instead.`

| Parameter | Type | Description |
|---|---|---|
| `save_dir` | string | Folder to save into. Empty means the attachment folder |
| `query`, `sender`, `recipient`, `subject`, `date_from`, `date_to`, `folder`, `has_attachment`, `attachment_name`, `attachment_ext`, `unread`, `mailbox` | | Same as in `search_emails` |
| `include_inline` | bool | true: also save inline attachments such as embedded images (default false) |
| `limit` | int | Maximum number of **emails**, 1 to 200 (default 50) |
| `offset` | int | Emails to skip, for paging |

### attachment_link

Makes a **one-time download link** for one attachment of an email. Claude uses it
whenever it doesn't run on your Windows PC (WSL, a container or sandbox, another
computer) or can't read Windows paths, and whenever it needs to read what an
attachment says (PDF, Word, Excel), because search results and `get_message` never
contain attachment content. The file lands as a real file in Claude's own working
folder, without you copying it over from the Windows side.

Clippy tells every client this up front: its MCP server instructions say to use
`attachment_link` in those cases right away, without asking you first.

| Tool | Where the file goes | Result |
|---|---|---|
| `get_attachment` | A Windows folder inside the [allowed folders](security.md#file-access) | A Windows path (`C:\...`) |
| `save_attachments` | One Windows folder, for many emails | A list of Windows paths |
| `attachment_link` | The shell's **current folder**, through `curl` | A link and a `curl` command |

The file's bytes never pass through Claude: the tool returns only the link, and the
shell downloads the file. Nothing about the attachment's content is indexed or put
into the conversation. `get_attachment` is unchanged and stays the right tool when
you want the file on the Windows side.

**No setup needed with Claude Code.** The download needs your auth token as well as
the link. The `curl` command reads the token from Claude Code's own MCP config on that
computer (`claude mcp get clippy`), which already has it if Claude can call Clippy at
all. `CLIPPY_TOKEN` is the fallback, for shells without `claude` or a server not named
`clippy`. See [Set CLIPPY_TOKEN](connect.md#set-clippy_token-for-downloads).

| Parameter | Type | Description |
|---|---|---|
| `id` | string, required | The id of an email, from `search_emails` |
| `filename` | string | File name of the attachment (whole name, case-insensitive) |
| `position` | int | 1-based position in the email's attachment list |

Choosing the attachment works exactly as in [`get_attachment`](#get_attachment): with
more than one attachment, pass `filename` or `position`; with neither, the error lists
the attachments so Claude can choose; with both, they must agree; inline attachments
can be fetched by name or position. There is no `save_dir`, because the file is not
saved to a folder you choose.

Result:

| Field | Meaning |
|---|---|
| `url` | `http://127.0.0.1:<port>/files/<link token>`. The link token is 43 characters of letters, digits, `-` and `_` |
| `filename` | The attachment's original name |
| `size` | Size in bytes of the copy Clippy made |
| `expires_at` | When the link stops working: 10 minutes after it was made, in your local time with the offset, for example `2026-11-15T14:35:00+01:00` |
| `curl` | The command to run in the shell (below) |
| `note` | What to do if the download fails (below) |

The `curl` command has this shape:

```bash
(t="$(claude mcp get clippy 2>/dev/null | sed -n 's/^ *Authorization: Bearer *//p' | tr -d '\r' | head -n 1)"; for k in "$t" "$CLIPPY_TOKEN"; do [ -n "$k" ] && curl -fsS -H "Authorization: Bearer $k" -o 'Q3 report.pdf' 'http://127.0.0.1:8765/files/<link token>' && exit 0; done; exit 1)
```

The real token is never in the result or the conversation: the shell looks it up
itself and never prints it. It tries the token in Claude Code's config first, then
`$CLIPPY_TOKEN` if that fails, so an outdated entry in one doesn't block the other.
Looking up the config takes about 3 seconds. The file name in the command is made safe to put in single quotes: characters Windows
doesn't allow in file names and every `'` become `_`, and a leading `-` or `.` is
replaced by `_`, so the name can never be taken for an option or be a hidden file. The file is saved with that name in the folder where the command runs,
and an existing file with the same name is overwritten by `curl`, so ask Claude to run
it in the folder you want.

How the link behaves:

- **One download only.** The first successful request uses the link up. Running the
  same command again gives `404`.
- **Expires after 10 minutes.** After that the link is gone, even if never used.
- **Needs both tokens.** The request must carry your bearer token and the link
  token. A request without a valid bearer token gets `401` and does **not** use the
  link up, so the same command can run again once the token is fixed.
- **Made at once.** Clippy saves the attachment through Outlook when the link is
  made, not when it is downloaded. The download then works even if Outlook closes
  or gets busy, and Outlook problems show up as normal tool errors instead of a
  `curl` failure.
- **Gone after use.** Clippy deletes its private copy right after the download
  (finished or interrupted), when the link expires, and when Clippy starts or
  exits. Changing the port or restarting the server also drops every open link,
  because the links name the old port. See
  [Security](security.md#attachment-download-links).
- The download is `GET` only (other methods get `405`) and the whole file is
  always sent.

**When the download fails**, the result's `note` tells Claude what to do, so it can fix
it or tell you right away:

| curl says | Meaning | What the note says to do |
|---|---|---|
| `401` | Neither the token in Claude Code's config nor `CLIPPY_TOKEN` was accepted | If `claude mcp list` shows the server with the URL `http://127.0.0.1:<port>/mcp` under a name other than `clippy`, use that name and run again. Otherwise tell you to copy the token line (Settings, Connection, **Copy WSL token line**) into `~/.bashrc` on that computer and restart Claude Code |
| Can't connect | That computer can't reach `127.0.0.1:<port>` | In WSL: turn on mirrored networking ([Connect](connect.md)). On another computer: forward the port first, for example `ssh -N -L 8765:127.0.0.1:8765 <user>@<windows-pc>` |
| `404` | The link was used or expired | Ask for a new link |

#### attachment_link limits

Expired links don't count. A link whose download is still running counts until the
download ends.

| Limit | Refusal text |
|---|---|
| 100 MiB per attachment | `The attachment is <n> MB; attachment_link handles up to 100 MB. Use get_attachment to save it on the Windows side.` (`<n>` is the size rounded up) |
| At most 10 open links | `Too many open download links (10). Download them or wait until they expire (10 minutes), then try again.` |
| At most 200 MiB of open links in total | `The open download links already hold 200 MB. Download them or wait until they expire, then try again.` |
| At most 20 links per rolling 10 minutes | `Too many download links in the last 10 minutes (20). Try again in <n> min.` (`<n>` is whole minutes, at least 1) |

Before Clippy asks Outlook for anything, it checks the number of open links, the
open bytes (refused when they already reach 200 MiB) and the rate, in that order.
The size limit is checked when Outlook reports the attachment's size, and again on
the saved copy. When the copy is registered, all four are checked once more (size
first); a link that would push the open total over 200 MiB is refused then, and
the copy is deleted.

Other errors:

| Situation | What the message says |
|---|---|
| No `id` | `id is required. Use the id from search_emails.` |
| Outlook isn't running, busy, or the email is gone | The same messages as in [Errors Claude may see](#errors-claude-may-see) |
| Several attachments and none chosen, or a name that doesn't match | The attachment list, as for `get_attachment` |
| The private folder can't be used | `Clippy can't use its private download folder. Use get_attachment instead.` |
| The server is restarting | `Clippy's server isn't running, so it can't make a download link. Try again in a moment.` |

??? example "Example request"
    "Get the PDF attached to the email about the Q3 numbers into this folder."

    Claude finds the email with `search_emails`, then calls `attachment_link` with
    its `id` and `filename="Q3 report.pdf"`. It gets back `size: 482113`, an
    `expires_at` ten minutes from now and the `curl` command above. In WSL, Claude
    runs the command and `Q3 report.pdf` appears in the current folder. If you ask
    it to run the same command again, `curl` fails with `404`, because the link
    was single use. Ask for a new link instead.

### upload_link

The reverse of `attachment_link`: it makes a **one-time upload link**, so a file that
sits where Claude works (WSL, a container or sandbox, another computer) can be
attached to a draft. Claude runs the `curl` command it gets back in the shell, the
file lands on your Windows PC, and Claude passes the path it gets
(`attach_as`) in `attachments` of [`create_draft`](#create_draft) or
[`reply_draft`](#reply_draft). Clippy's server instructions tell Claude to do this on
its own instead of asking you to attach the file by hand.

The file's bytes never pass through Claude, and nothing about the file is indexed.

| Parameter | Type | Description |
|---|---|---|
| `filename` | string, required | The name the attachment gets, like `report.xlsx`. Only the file name counts: a folder in front is dropped, and characters Windows doesn't allow become `_` |

Result:

| Field | Meaning |
|---|---|
| `url` | `http://127.0.0.1:<port>/uploads/<link token>` |
| `filename` | The name the file will have |
| `attach_as` | The Windows path the file will have, `<attachment folder>\uploads\<16 random hex characters>\<filename>`. Pass this in `attachments` |
| `max_bytes` | `26214400` (25 MB) |
| `expires_at` | When the link stops working: 10 minutes after it was made |
| `curl` | The command to run in the shell (below) |
| `note` | Where to run it, and what to do if the upload fails |

The `curl` command finds the token exactly like the [download command](#attachment_link),
and sends the file with `-T`:

```bash
(t="$(claude mcp get clippy 2>/dev/null | sed -n 's/^ *Authorization: Bearer *//p' | tr -d '\r' | head -n 1)"; for k in "$t" "$CLIPPY_TOKEN"; do [ -n "$k" ] && curl -fsS -H "Authorization: Bearer $k" -T 'renewal options.xlsx' 'http://127.0.0.1:8765/uploads/<link token>' && exit 0; done; exit 1)
```

Claude runs it in the folder that holds the file, or puts the file's path in place of
the name after `-T`. On success `curl` prints
`{"attach_as":"C:\\Users\\...\\renewal options.xlsx","filename":"renewal options.xlsx","size":48213}`.

How the link behaves:

- **One upload only, 10 minutes.** The link is used up as soon as an upload starts,
  even if it then fails. A request without a valid bearer token (`401`) doesn't use it
  up.
- **Up to 25 MB.** A bigger file gets `413` and nothing is kept. An empty file gets
  `400`.
- **Where the file goes.** Into a new folder with a random name under
  `uploads` in your attachment folder (by default
  `%USERPROFILE%\Downloads\Clippy's Revenge\uploads`). That folder is always an
  allowed folder, so `create_draft` and `reply_draft` accept the path.
- **Cleaned up after a day.** Outlook copies the file into the draft, so the upload is
  needed only until the draft exists. Clippy deletes upload folders older than 24
  hours (at start and then once an hour). It only touches folders with a 16-character
  hex name in `uploads`, and only the files directly in them.
- The upload is `PUT` only (other methods get `405`). Changing the port or restarting
  the server drops open upload links, as for downloads.

**When the upload fails**, the note tells Claude what to do:

| curl says | Meaning | What to do |
|---|---|---|
| `401`, or can't connect | Token or connection problem | The same fixes as for [downloads](#attachment_link) |
| `413` | The file is over 25 MB | Attach it in Outlook yourself, or share it as a link |
| `404` | The link was used or expired | Ask for a new link |

Limits: at most 10 open upload links and 20 per rolling 10 minutes.

| Situation | What the message says |
|---|---|
| No `filename` | `filename is required: the name of the file to upload, like report.xlsx.` |
| No attachment folder set | `Clippy's attachment folder isn't set. Set it in the Clippy tray under Settings, then try again.` |
| 10 open links | `Too many open upload links (10). Use them or wait until they expire (10 minutes), then try again.` |
| 20 links in 10 minutes | `Too many upload links in the last 10 minutes (20). Try again in <n> min.` |
| The server is restarting | `Clippy's server isn't running, so it can't make an upload link. Try again in a moment.` |

??? example "Example request"
    "Reply to Evan's quote email, ask for the extension, and attach the renewal
    spreadsheet in this folder."

    Claude calls `upload_link` with `filename="renewal options.xlsx"`, runs the `curl`
    command in the folder with the spreadsheet, then calls `reply_draft` with the
    email's `id`, the text and `attachments=["<attach_as>"]`. The reply draft with
    the spreadsheet attached appears in Drafts.

## Drafts

Drafts are only ever **saved** to the Drafts folder. You review and send them from
Outlook. Nothing is sent by these tools. Drafts made by these tools carry a hidden
marker that says Clippy's tools created them (AI drafts have their own marker, see
[AI drafts](ai-drafts.md)).

### create_draft

Creates a new draft. The default signature is added below the text when you have
one set. Every attachment path is checked before anything is created; if one is
refused, nothing is created, and the error ends with `Nothing was created.`
Checks run in this order: mailbox (`all` is refused), recipients (`to` needs at
least one), attachments. Line breaks in the subject become spaces.

| Parameter | Type | Description |
|---|---|---|
| `to` | string, required | Recipients, separated by `;` |
| `subject` | string, required | Subject line |
| `body` | string, required | Plain text, or an HTML fragment when `html` is true |
| `cc` | string | Same format as `to` |
| `bcc` | string | Same format as `to` |
| `html` | bool | true when `body` is HTML (default false) |
| `attachments` | string[] | Paths to existing files in allowed folders, or `attach_as` from [`upload_link`](#upload_link). Relative paths resolve under the attachment folder |
| `mailbox` | string | Empty means your own mailbox, or an enabled shared mailbox. The draft goes to that mailbox's Drafts folder and is sent on its behalf |

Returns `id`, `subject`, `mailbox` (empty for your own) and `signature_added`.

??? example "Example request"
    "Draft an email to my manager asking for the Q3 numbers."

    Claude calls `create_draft` with `to` set to your manager's address,
    `subject="Q3 numbers"` and a `body`. The draft appears in Drafts. You edit and
    send it yourself.

### reply_draft

Creates a reply draft to an email. The body is placed above the quoted original,
followed by your reply signature when one is set. Attachments work as in
[`create_draft`](#create_draft): every path is checked before anything is created.
Checks run in this order: `id`, mailbox, attachments.

!!! note "Subjects start with `Re::`"
    Reply subjects start with `Re:: ` (a double colon). This is intentional.

| Parameter | Type | Description |
|---|---|---|
| `id` | string, required | Id of the email to reply to, from `search_emails` |
| `body` | string, required | Plain text reply, or an HTML fragment when `html` is true |
| `reply_all` | bool | true: reply to all recipients (default false) |
| `html` | bool | true when `body` is HTML (default false) |
| `mailbox` | string | Empty means the mailbox the original is in, or an enabled shared mailbox |
| `attachments` | string[] | Paths to existing files in allowed folders, or `attach_as` from [`upload_link`](#upload_link). Relative paths resolve under the attachment folder |

Returns `id`, `subject`, `mailbox` and `signature_added`. `mailbox` defaults to the
mailbox the original email is in.

## Calendar

See [Calendar and meetings](calendar.md) for how these fit together.

### list_events

Lists calendar events in a time window, with recurring events expanded into
instances. Sorted by start, at most 500. Defaults to the next 7 days.

| Parameter | Type | Description |
|---|---|---|
| `start` | string | Window start. Default: today 00:00 |
| `end` | string | Window end. A date-only end covers that whole day. Default: `start` plus `days` |
| `days` | int | Window length in days when `end` isn't given, 1 to 366 (default 7). Outside that range: `days must be between 1 and 366.` |
| `mailbox` | string | An enabled shared mailbox's calendar. Empty means yours |

The result has the resolved `start` and `end` of the window, `count`, `truncated`
(true when the 500 limit was reached) and `events[]`. Each event has `id`,
`subject`, `start`, `end`, `all_day`, `location`, `organizer`, `is_recurring` and
`busy_status` (`free`, `tentative`, `busy`, `out_of_office` or
`working_elsewhere`). An `end` that isn't after `start` gives `end must be after
start.`

### find_free_times

Finds times when everyone is free, from Outlook free/busy. Nothing is booked.
Returns numbered suggestions (whole free blocks) with `start`, `end`, `adjacent` and
a ready-to-show `text`, and `offers`: options of exactly `duration_minutes`, with
`offer_text` ready to paste into an email. People whose free/busy can't be read (for
example, people outside your organization) are listed in `unknown_attendees` and
ignored.

**Ranking.** Times right before or after one of your meetings, or at the start or end
of your working day, come first (within 15 minutes of a meeting, on the same day),
then times next to a tentative meeting, then everything else, each group in date
order. `adjacent` says which: `busy`, `day_edge`, `tentative` or `none`. The working
day is `earliest_hour` to `latest_hour`, or the hours from Settings.
Free/busy can't tell a meeting from other busy time, so "next to a meeting" means
"next to busy time". Without your own calendar (`include_me=false`, or your free/busy
can't be read), every time is `none`. Whether tentative time blocks a slot follows
**Tentative counts as busy** in [Settings](settings.md#scheduling), and the zone
label (`PT` below) follows **Time-zone label**.

**Offers.** `offers` and `offer_text` hold at most `max_suggestions` options of
exactly `duration_minutes`, in the same ranking, one per line. Options are taken in
30-minute steps from the start of each free block (plus one that ends exactly at
its end) and never overlap each other:

```
1. Tue 11/18  10:00–11:00 PT  (19:00–20:00 CET)
2. Wed 11/19  14:00–15:00 PT  (23:00–00:00 CET)
```

**Time zones and days.** For each recipient outside your organization, Clippy looks up
the time zone itself (never online; see
[Where the zones come from](calendar.md#where-the-zones-come-from)) and each line also
shows the time in up to 3 of those zones, west to east, with the day name when the
day differs:

```
1. Tue 12/2  10:00–11:00 PT  (13:00–14:00 ET, 19:00–20:00 CET)
2. Tue 12/2  17:00–18:00 PT  (Wed 10:00–11:00 JST)
```

Options that are between 08:00 and 18:00 in every shown zone come first. If there are
fewer than wanted, the rest follow in a second list, numbered on from the first,
headed `Outside European office hours:` when every shown zone is European and
`Outside office hours in some time zones:` otherwise. Each offer has `list`: `main`
or `outside_hours`. With a recipient outside your organization, the options are also
spread over at least two days when the calendar allows, at most half of them
(rounded up) on one day. Zones with a short name show it (`ET`, `CET`, `JST`, and so
on, the same all year); others show `UTC+8` or `UTC+5:30`. If your own offset equals
a zone's, that zone is left out.

`time_zones` adds zones you know the recipients are in. `offer_cet=true` (for someone
in Europe whose zone Clippy doesn't know) adds CET after them; it is one of the
up to 3 shown zones. If your PC is already on Central European time, there is no CET
part for it. See [Meeting times in AI drafts](ai-drafts.md#meeting-times).

| Parameter | Type | Description |
|---|---|---|
| `recipients` | string, required | Attendees as `Name <email>; Name <email>`. At most 50. May be empty when `include_me` is true |
| `duration_minutes` | int | Minimum free block length, and the exact length of each offer, 1 to 1440 (default 60) |
| `days_ahead` | int | Calendar days to search, counted from the day of `date_from`, 1 to 60 (default 10) |
| `date_from` | string | Start date or date-time. Default: now |
| `earliest_hour` | int | Working-hours start, 0 to 23. Default: from [Settings](settings.md) |
| `latest_hour` | int | Working-hours end, 1 to 24, later than `earliest_hour`. Default: from Settings |
| `business_days_only` | bool | Skip Saturdays and Sundays. Default: from Settings |
| `include_me` | bool | Also check the calendar owner (default true) |
| `max_suggestions` | int | 1 to 20 (default 5). Also the most `offers` returned |
| `mailbox` | string | Empty means your calendar, or an enabled shared mailbox |
| `offer_cet` | bool | Set to true when the person you are writing to is in Europe and `recipient_zones` shows no European zone for them: each offer also shows the time in CET, and options between 08:00 and 18:00 in every shown zone come first, with the others in a second list (default false) |
| `time_zones` | string | Extra time zones to show, up to 3, separated by `,` or `;`: IANA names such as `America/New_York`, short names such as `PT`, `ET`, `CET`, `UK`, `IST` or `JST`, or offsets such as `UTC+5:30`. Blank entries are ignored. More than 3 gives `time_zones takes at most 3 time zones.`; an unknown one gives `Unknown time zone "<input>". Use an IANA name such as America/New_York or Asia/Tokyo, a short name such as PT, ET, CET, UK, IST or JST, or an offset such as UTC+5:30.` Checked before Outlook is called |

The result has `suggestions[]` (`n`, `label`, `start`, `end`, `adjacent`), `text`,
`offers[]` (`n`, `label`, `start`, `end`, `adjacent`, `list`), `offer_text`,
`unknown_attendees[]`, `attendees[]` (the people whose free/busy was read, with
name and email) and `recipient_zones[]`: one entry per recipient outside your
organization, in recipient order, with `email`, `zone` (the zone id or null), `label`
(for example `ET`, or an offset such as `UTC+8`, or null) and `source`: `user` (set
with `set_domain_time_zone`), `headers` (learned from the `Date` headers of mail you
received), `tld` (the country in the address) or `none`. It is empty when there is no
free time to offer or no recipient outside your organization. `start` and `end` are local times with offset, for example
`2026-10-15T13:00:00-07:00`. With no suggestions, `text` says why: no readable
free/busy, or no free block in the days searched. The server remembers nothing
between calls, so to book option N, Claude passes that option's `start` and `end`
to `create_meeting_draft`.

If `offer_cet` is true but the PC has no Central European time zone, the offers have
no CET part, and a warning is written to the log once. To find a recipient's zone,
Clippy may read the `Date` header of up to 12 of your indexed emails per call (Outlook
must be running); only the offset is kept.

??? example "Example request"
    "Find an hour next week for me and the two people on this email. One of
    them is in Berlin."

    Claude calls `find_free_times` with `recipients` set to their two addresses,
    `duration_minutes=60`, `date_from` set to next Monday
    and `offer_cet=true`, then pastes `offer_text` into the email it drafts.

### set_domain_time_zone

Remembers the time zone of everyone at an email domain outside your organization, so
that `find_free_times` and AI drafts show meeting times in it. Claude uses it only when
you say Clippy has someone's time zone wrong or missing. The zone is kept in your own
index until you clear it or use **Rebuild index…**. It changes nothing in Outlook. See
[Where the zones come from](calendar.md#where-the-zones-come-from).

| Parameter | Type | Description |
|---|---|---|
| `domain` | string, required | A domain such as `example.org`, `@example.org`, or an address such as `bob@example.org` (the part after the last `@` is used) |
| `time_zone` | string | An IANA name such as `America/New_York`, a short name such as `PT`, `ET`, `CET`, `UK`, `IST` or `JST`, or an offset such as `UTC+5:30`. Empty forgets the remembered zone |

The result has `domain`, `time_zone` (the zone id now in effect for the domain, or
null), `label` (for example `JST`, or an offset such as `UTC+8`, or null) and `source`:
`user`, `headers`, `tld` or `none`. After clearing, the zone in effect may come from
`headers` or `tld` again. Refusals:

| Situation | What the message says |
|---|---|
| Not a domain | `"<input>" isn't a domain. Pass a domain such as contoso.com or an address such as bob@contoso.com.` |
| Your own address isn't known yet | `Clippy doesn't know your own email address yet, so it can't tell whether that domain is outside your organization. Try again once Outlook is ready.` |
| Your own organization | `That's your own organization's domain. Clippy adds time zones only for people outside your organization.` |
| A mail provider such as `gmail.com` | `<domain> is a mail provider used all over the world, so Clippy can't give it one time zone. Pass time_zones to find_free_times for this meeting instead.` |
| Unknown zone | `Unknown time zone "<input>". Use an IANA name such as America/New_York or Asia/Tokyo, a short name such as PT, ET, CET, UK, IST or JST, or an offset such as UTC+5:30.` |
| Index not open | `Clippy's index isn't open, so it can't remember time zones right now. Try again in a minute.` |

??? example "Example request"
    "Clippy shows the wrong time zone for people at example.org. They are in Tokyo."

    Claude calls `set_domain_time_zone` with `domain="example.org"` and
    `time_zone="Asia/Tokyo"`. The result has `source: "user"` and `label: "JST"`.

### create_meeting_draft

Saves a meeting in your calendar **without sending it**. Clippy never sends
anything. You add the Zoom or Teams link in Outlook and send the invite yourself. See
[Meeting drafts](calendar.md#meeting-drafts) for the whole workflow.

The meeting gets the category **Clippy draft invite**, is listed in the tray under
**Draft invites**, and counts toward the tray icon's badge. If the invite answers an
email, pass `reply_to_id` and a note is saved in Drafts.

Every recipient must resolve in Outlook, or nothing is created. In **Disabled** mode
(see [Settings, Scheduling](settings.md#scheduling)) the tool refuses with `Meeting drafts
are disabled in Clippy's Revenge. Ask the user to enable them in the tray settings
(Meeting invites: Draft only), then try again.` Clippy checks the arguments first, then
`reply_to_id`, then the recipients, and only then creates and saves the meeting.
With `mailbox`, you need delegate or editor rights on that mailbox's calendar, or
the tool refuses. Each call adds one line to [Activity](activity.md), such as
`meeting draft saved for 2 attendees: Thu 10/15 10:00–11:00`, or `meeting draft not
created: <reason>` when it fails. The body never appears there.

| Parameter | Type | Description |
|---|---|---|
| `recipients` | string, required | Attendees as `Name <email>; Name <email>` or bare emails, separated by `;` |
| `subject` | string, required | Meeting subject |
| `start` | string, required | Local start date-time, e.g. `2026-03-01T14:30`. A date without a time is not accepted. An offset is converted to local time |
| `end` | string, required | Local end date-time, after `start` and in the future |
| `body` | string | Plain-text invite body |
| `location` | string | Location, for example a room |
| `mailbox` | string | An enabled shared mailbox to save the meeting in. Empty means yours |
| `reply_to_id` | string | The `id` of the email that asked for the meeting (from `search_emails`). Saves a note in Drafts as a reply to it. An unknown id is an error and nothing is created |

To book option N of a `find_free_times` result, or of times offered in a draft, pass
that option's start and end.

!!! note "No Teams or Zoom link"
    Outlook's object model has no supported call to add a Teams or Zoom link. The
    result always tells Claude that the meeting has none and that you add it in
    Outlook. The old `teams` argument is gone.

The result has:

| Field | Meaning |
|---|---|
| `status` | Always `saved_as_draft` |
| `message` | For Claude: the meeting was saved without sending, it has no Teams or Zoom link, and it is listed in the tray under Draft invites. With a note, it adds `A note was saved in Drafts as a reply to the email.` |
| `subject`, `start`, `end` | What was saved. Times are in the same format as `find_free_times` |
| `mailbox`, `organizer`, `recipients` | Whose calendar it is in, who organizes it and who is invited |
| `category` | `Clippy draft invite`, or null if the category couldn't be set (the meeting is still saved) |
| `note_draft_id` | Only with `reply_to_id`: the id of the note draft |
| `note_error` | Only if the note failed: the meeting is saved, but the note in Drafts couldn't be created |

!!! example
    Claude calls `create_meeting_draft` with `recipients` set to the sender's address,
    `subject="Project sync"`, `start="2026-10-15T10:00"`, `end="2026-10-15T11:00"` and
    `reply_to_id` set to the id of the sender's email. The meeting appears unsent in your
    calendar, a note reply appears in Drafts, and the tray shows **Draft invites (1)**.

## Errors Claude may see

Every tool error is a plain sentence that tells Claude what to do next. Common ones:

| Situation | What the message says |
|---|---|
| Outlook isn't running | `Outlook is not running. Ask the user to start Outlook (tray → Start Outlook) and try again.` |
| Outlook is busy | `Outlook isn't responding. It may be busy, offline or showing a dialog box. Ask the user to check Outlook, then try again. If this call was creating a draft or a meeting, check Outlook for it before retrying.` |
| Index can't be opened | `The email index could not be opened; see the tray (Error state). Restart Clippy or use Rebuild index.` |
| Unknown or disabled mailbox | `Mailbox "<input>" is not configured or not enabled. Available mailboxes: <list>. To use another shared mailbox, ask the user to enable it in the Clippy tray menu under Shared mailboxes.` |
| Mailbox enabled but not in your Outlook profile | `Mailbox "<address>" is configured but is not open in Outlook. Ask the user to add it to their Outlook profile, then try again.` |
| `mailbox="all"` on a tool that doesn't support it | `Mailbox "all" only works with search tools. Use one mailbox: <list>.` (`create_draft` and `reply_draft` word the second sentence a little differently) |
| Unknown email `id` | `Email "<id>" was not found in Outlook. It may have been deleted or moved to a folder that isn't indexed. Run search_emails again to get a current id.` |
| `attachment_link` refused | One of the [limit messages](#attachment_link-limits) |
| `upload_link` refused | One of the [upload_link messages](#upload_link) |
| Path outside the allowed folders | `Path '<path>' is not allowed: <reason>. Allowed folders: <list>.` See [file access](security.md#file-access) |
| Meeting drafts turned off | See [create_meeting_draft](#create_meeting_draft) |

Tool errors are not written to the log with their text, because they can quote what
was searched for.