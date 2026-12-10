# Changelog

The full list of releases, with downloads, is on
[GitHub](https://github.com/dirkpetersen/clippys-revenge/releases).

## v0.1.8 - 2026-12-10

Meeting drafts you don't want to send can be dismissed, and the Teams forwarder deploy says when the flow is off.

- **Dismiss a meeting draft by removing its category.** A meeting draft you don't want
  to send leaves **Draft invites** and the tray badge once you remove the **Clippy
  draft invite** category from it. Before, it stayed listed until it was sent,
  cancelled or deleted. See [The category](calendar.md#the-category).
- **Teams forwarder deploy checks that the flow is on.** Power Automate can import the
  forwarder switched off without an error; the deploy script now says so and how to
  switch it on.

## v0.1.7 - 2026-12-09

Claude can now attach files to drafts from WSL, a sandbox or another computer.

- **Claude can attach files from WSL or another computer.** The new
  [`upload_link`](tools.md#upload_link) tool is the reverse of `attachment_link`: Claude
  uploads a file from its own folder with a one-time `curl` command (up to 25 MB), then
  attaches it to a draft. Clippy's server instructions tell Claude to do this instead of
  asking you to attach the file by hand. Uploads land in `uploads` in your attachment
  folder and are removed after a day.
- **Reply drafts can have attachments.** `reply_draft` now takes `attachments`, like
  `create_draft`.

## v0.1.6 - 2026-12-09

Claude now works with attachments from WSL or another computer without extra setup,
Teams chats can be forwarded into Outlook, and Cancel in Settings works again.

- **Claude finds attachments on its own, also from WSL or another computer.** Clippy
  now sends MCP server instructions: in WSL, a sandbox or on another computer, Claude
  uses `attachment_link` right away instead of saving to Windows folders it can't
  read, and it knows it can download a PDF, Word or Excel attachment to read it.
  `get_attachment`, `save_attachments` and `get_message` point to it too.
- **Download links need no token setup with Claude Code.** The `curl` command reads
  Clippy's token from Claude Code's own config (`claude mcp get clippy`);
  `CLIPPY_TOKEN` is only the fallback. When a download fails, the result says what to
  do: a different server name or the token line for `401`, mirrored networking or an
  SSH port forward when the computer can't connect. See
  [attachment_link](tools.md#attachment_link).
- **Teams integration.** A new companion in
  [`integrations/teams`](https://github.com/dirkpetersen/clippys-revenge/tree/main/integrations/teams)
  forwards your Teams chats into a **Teams** folder in Outlook (a Power Automate flow in
  your own account plus an Outlook rule). Add the folder to the index and Claude searches
  chats and email together. Clippy itself is unchanged. See [Teams integration](teams.md).
- **Fixed: Cancel in Settings did nothing.** **Cancel** and Esc now close the Settings
  window without saving. **Close** in the writing-style **View** window works again too.

## v0.1.5 - 2026-12-04

Claude Code can now see what Clippy itself did, two log problems are fixed, and AI drafts
cost and lag less. Clippy has sixteen tools. Nothing is sent, no email is deleted or
moved, and the new tools are read-only: they never return mail, draft or Claude text.

- **Clippy's own records in `query_index`.** Six new views, `clippy_decisions`,
  `clippy_drafts`, `clippy_revisits`, `clippy_calls`, `clippy_edits` and `clippy_zones`,
  hold what AI drafting did: outcomes, rules, states, Claude calls and tokens (including
  prompt-cache numbers), how much you edited drafts, and learned time zones. Numbers and
  outcomes only. Example: which mail was skipped this week, and why.
- **New tool `explain_draft_decision`.** Give it an email id and it says in plain words
  what AI drafting did with it and why: drafted (and what happened to the draft), no
  reply needed, low confidence, skipped by a rule, failed, or not looked at yet (AI drafts
  off, mailbox off, not in the Inbox, too old, would be skipped).
- **New tool `clippy_health`.** Version and uptime, the Outlook connection, the last sync
  per mailbox and folder, whether AI drafts are on and the last pass, Claude usage today
  and over 7 days, and recent warnings and errors. It is also the first thing to ask for
  when something seems wrong: see [Troubleshooting](troubleshooting.md).
- **Prompt caching.** With an API key, the constant part of a draft request (instructions,
  facts, writing style) is cached for 5 minutes, so later calls in the same pass or
  rescan read it at a fraction of the price. Claude Code calls are unchanged. See
  [Prompt caching](ai-drafts.md#prompt-caching).
- **Your edits reach your style sooner.** A new setting, **Also update after I've edited
  10 drafts** (on by default, under **Update weekly**), refreshes your writing style once
  you have edited and sent 10 of Clippy's drafts since the last update, at most once every
  7 days. See [Re-learning after 10 edited drafts](ai-drafts.md#re-learning-after-10-edited-drafts).
- **Fix: sync when Outlook hands back a null store.** While busy, Outlook can return an
  empty store in a list of stores. That made a sync cycle and Clippy's read of your
  address fail with a `NullReferenceException`. Clippy now skips such entries and goes on,
  in every place that walks an Outlook list.
- **Quieter log for refused tool calls.** When Clippy refuses a tool call on purpose (for
  example `get_attachment` for a path that isn't allowed), the log no longer shows an Error
  line for it. It shows one Information line, `Tool <name> refused the call.`, and Claude
  gets the same message as before.
- **Privacy of the new log buffer.** For `clippy_health`, Clippy keeps its newest 500
  warnings and errors in memory only, cleaned of addresses, links, paths and keys, with
  exception type names but never exception messages. See
  [Security](security.md#clippys-own-records).

See [Tools](tools.md#clippy-itself) and [AI drafts](ai-drafts.md#re-learning-after-10-edited-drafts).

## v0.1.4 - 2026-11-28

Clippy now reaches Claude through an API key first, and helps you set it up. Nothing is
sent, no email is deleted or moved, and drafts are still only saved.

- **Setup window.** A new window, **Set up AI drafts**, opens on the first run. It asks
  for an Anthropic API key first. Only if you choose **I don't want to use an API key**
  does it help with Claude Code for Windows: **Install Claude Code** opens a PowerShell
  window that runs `irm https://claude.ai/install.ps1 | iex` (shown before you click),
  **Sign in to Claude Code** opens a Claude Code window where you sign in with your
  organization's Claude account, and **Re-check** looks again. It never turns AI drafts
  on by itself.
- **For existing users: Set up AI….** The window doesn't open by itself after an update.
  Open it from the tray: **AI drafts**, **Set up AI…**.
- **`ANTHROPIC_API_KEY` is used.** If the variable is set on your PC, Clippy can use that
  key. The setup window shows it as a mask such as `sk-ant-…a1b2` and offers **Store this
  key in Clippy**; Settings has a line for it and a **Store in Clippy** button. It is
  never shown in full, stored by itself or written to the log.
- **New default, Automatic.** The saved API key first, else `ANTHROPIC_API_KEY`, else
  Claude Code. If Clippy picks a source and it fails, it doesn't switch to another one.
  The tray's **AI drafts** menu shows which one is in use (`Uses the saved API key`,
  `Uses the API key from ANTHROPIC_API_KEY`, `Uses Claude Code`), and Activity notes when
  it changes.
- **Your old setting is migrated once.** If your setting was **Claude Code on this PC**,
  the first start of 0.1.4 changes it to **Automatic**, unless you had saved an API key
  before (then Claude Code stays). A choice you make later, in Settings or in the setup
  window, is kept. **Anthropic API key** is unchanged.
- **Claude Code never gets your key.** Clippy removes `ANTHROPIC_API_KEY` from the
  environment of every Claude Code process it starts, so Claude Code keeps using your
  Claude sign-in.
- **Billing is different.** An API key is billed per token to the Anthropic API account
  it belongs to. Claude Code uses your Claude subscription, or your organization's Claude
  account. The setup window and Settings say so.
- **The key box shows `************`** while a key is saved. That is a fixed placeholder,
  not your key. Typing replaces it, and **Remove key…** is the only way to delete the key.
- **Clearer status lines.** They now say where the key comes from, for example
  `✓ Saved API key works (<model>)` or `✓ API key from ANTHROPIC_API_KEY works (<model>)`.

See [AI drafts](ai-drafts.md#set-up).

## v0.1.3 - 2026-11-28

Meeting times now work for people in other time zones. Clippy has fourteen tools. Nothing
is sent, no email is deleted or moved, and Clippy makes no online lookup.

- **Spread over days.** When someone outside your organization is invited, the times
  Clippy offers (in `find_free_times` and in AI drafts) fall on at least two days when
  your calendar allows, with at most 3 of 5 on one day.
- **Next to your meetings first.** Times right before or after your meetings, or at the
  start or end of your working day, are ranked first. `find_free_times` reports the
  second case as `adjacent: day_edge`.
- **Office hours of the other side.** An option counts as in office hours when it is
  between 08:00 and 18:00 in every shown zone. Those come first, and the rest follow in
  a second list headed `Outside European office hours:` or, when a shown zone isn't in
  Europe, `Outside office hours in some time zones:`.
- **Up to 3 recipient zones per line.** Each option shows the time in the zones of the
  people outside your organization, for example `(13:00–14:00 ET, 19:00–20:00 CET)`,
  west to east, with the day name when the day differs. Zones without a short name show
  an offset such as `UTC+8`. A Central European time part on the next day now also
  shows its day name. `find_free_times` has a new `time_zones` parameter for zones you
  name, and its result has `recipient_zones` that says what Clippy found and where it
  came from.
- **Zones learned locally.** Clippy works out a person's zone from the time zone offset
  in the `Date` header of mail you received from their domain, and from a built-in
  table of country domains. There is no online lookup. Only the domain, the offset, the
  date and the zone name are stored, in your own index. The header text is never stored.
  Mail stamped `+0000` and mail from inside your organization teach nothing; see
  [Time zones](calendar.md#time-zones-of-people-outside-your-organization).
- **New tool: `set_domain_time_zone`.** If a domain's zone is wrong, tell Claude and it
  remembers the right one for everyone at that domain. Pass an empty zone to forget it.
  A rebuild of the index forgets zones you set. See
  [`set_domain_time_zone`](tools.md#set_domain_time_zone).
- **Writing-style skill.** The meeting-times section is now version `v3`. Clippy
  updates it by itself at start-up if you haven't edited the skill.

## v0.1.2 - 2026-11-16

- Fixed: the one-time pass that fills in thread data for mail indexed by older versions
  failed on some Outlook profiles, because Outlook refused Clippy's draft-marker column.
  It retried on every sync and never finished. Now the marker is read as missing in that
  case and the pass completes.

## v0.1.1 - 2026-11-16

Clippy now has thirteen tools. AI drafts use much more context (facts about you, related
mail, attachment text, how you edit drafts), and attachments can be handed to a shell
as real files. Nothing is ever sent, and no email is ever deleted or moved except
Clippy's own outdated AI drafts, as before.

### New tool: attachment download links

- **`attachment_link`.** Claude Code in WSL (or any shell) gets an attachment as a real
  file in its own working folder. Clippy makes a one-time download link and a `curl`
  command; the shell downloads the file, so the content never passes through the model.
  A link works once and expires after 10 minutes. Limits: 100 MiB per attachment, 10
  open links, 200 MiB open in total, 20 links per rolling 10 minutes. `get_attachment`
  is unchanged. See [`attachment_link`](tools.md#attachment_link).
- **Set `CLIPPY_TOKEN` in WSL.** The download needs your bearer token as well as the
  link, so add `export CLIPPY_TOKEN=<token>` to `~/.bashrc` once. Settings, Connection
  has a masked **WSL token line** and a **Copy WSL token line** button. After
  **Regenerate auth token** copy the line again. See
  [Connect](connect.md#set-clippy_token-for-downloads).
- **Private download folder.** Clippy keeps a copy of the attachment in
  `%LOCALAPPDATA%\ClippysRevenge\links\`, readable by your Windows user only, and
  deletes it after the download, on expiry and at app start. Nothing is indexed, and
  link tokens are masked in logs. See
  [Security](security.md#attachment-download-links).
- **Activity.** Downloads appear as `attachment download` or `attachment download
  failed`.

### Smarter AI drafts

- **Facts about you.** A new Claude Code skill file,
  `%USERPROFILE%\.claude\skills\my-email-context\SKILL.md`, holds facts about you (role,
  links, office hours, standard answers, who people are) and how you want replies
  written. Clippy creates a template once after consent, then adds your text to every AI
  draft request, so drafts use your real Zoom link instead of a placeholder. Your reply
  preferences win over the writing style, but never over the fixed rules (nothing is
  sent, mail is data, unknown facts stay `[[…]]` placeholders). Claude Code reads the
  file too. Comments are ignored and files over 16 KiB are not used. Tray, AI drafts,
  **Edit my facts…** opens it in Notepad (and creates the template if it is missing),
  and Settings shows `Facts about you: filled in`, `template only` or `not found`. See
  [Facts about you](ai-drafts.md#facts-about-you).
- **Related earlier mail.** Each draft request carries up to 5 earlier emails from the
  same mailbox (last 12 months, same topic or same people, including your own replies to
  that sender, own text only, 4,000 characters in all) so a reply fits the history. Turn
  it off with **Include related earlier emails** in Settings. If you consented earlier,
  Clippy tells you once. This is new data sent to Claude: see
  [Security](security.md#ai-drafts-data-flow) and
  [Related earlier mail](ai-drafts.md#related-earlier-mail).
- **A reason line on every AI draft.** Each draft starts with a yellow `Clippy: …`
  line (at most 160 characters, links shown as `[link]`) saying what the email asks and
  what the draft answers. Delete it before sending. Deleting it counts as editing the
  draft, so Clippy won't revisit or move that draft. A line left in sent mail is removed
  before Clippy shows that mail to Claude again. Turn it off with **Start each draft with
  a highlighted note on why it was drafted**. See
  [The reason line](ai-drafts.md#the-reason-line).
- **Attachments and shared files in AI drafts.** Clippy reads the text of PDF, Word,
  Excel, PowerPoint, text, HTML and `.eml` files (and attached emails) of the email and
  its thread, and of OneDrive and SharePoint files linked in them that are already synced
  to your PC, and sends it to Claude for that one draft. Limits: 25 MB and 20,000
  characters per file, 20 files and 40,000 characters per draft, 10 seconds per file and
  20 seconds per draft. Images, scans and old formats (`.doc`, `.xls`, `.ppt`, `.rtf`,
  `.zip`) aren't read. Files Clippy couldn't read get a yellow `Clippy: Couldn't read …`
  note at the top of the draft (at most 5). New setting **Read attachments and synced
  shared files for drafts**, on by default. If you consented earlier, Clippy tells you
  once; new consents name it. **This sends new data to Claude**: see
  [Attachments and shared files](ai-drafts.md#attachments-and-shared-files) and
  [Security](security.md#attachment-text-and-shared-files).
- **Shared files: synced only, and only from you or your organization.** Clippy looks
  only at links to OneDrive and SharePoint (`*.sharepoint.com`, `onedrive.live.com`,
  `d.docs.live.net`, `1drv.ms`, also inside Safe Links), at most 10 per email, and reads
  a file only when the link points into a folder that is already synced to this PC.
  Sharing links such as `1drv.ms`, `onedrive.live.com` or "specific people" links can't
  be matched to a synced file and get the `not synced to this PC` note. Clippy makes no
  network request (no Graph, no sign-in). An online-only file is downloaded by your own
  OneDrive client. Other links are never touched. Links are read only from the text each
  person wrote: links in quoted replies, forwarded mail and `>`-quoted lines are ignored.
  If your own address is at a free or consumer mail provider (outlook.com, gmail.com and
  the like), only links you sent yourself (or the shared mailbox's own address) are read.
- **Nothing stored.** The attachment text is never written to the index, settings, logs
  or Activity. Outlook attachments pass through the private folder
  `%LOCALAPPDATA%\ClippysRevenge\ai-files\` and are deleted at once and at start-up.
- **Token tally.** A greyed line `Today: 18 AI calls, ~210k tokens (in 190k / out 20k)` at
  the top of the tray's **AI drafts** menu and in the Activity window. See
  [Token tally](ai-drafts.md#token-tally).
- **Learning from how you edit drafts.** When you send a reply that began as an AI draft,
  Clippy compares the two (after a sync of your mailbox, at most every 5 minutes) and
  keeps a redacted pair in its local index: up to 20 edited pairs with text, at most
  1,500 characters per side, deleted after 30 to 90 days. The recorded draft text is the
  reply Claude wrote after Clippy added the meeting times. A reply that is 98 percent or
  more the same counts as sent unchanged and keeps no text. Drafts that used attachment
  text are never kept. At the next writing-style update (weekly, or **Regenerate**), if
  at least 3 pairs exist, up to 20 are sent to Claude, which adds a section "Edits I
  usually make to drafts" to your style skill. It adds no Claude call. New setting
  **Learn from how I edit Clippy's drafts**, on by default; if you consented earlier,
  Clippy tells you once; new consents name it. **This sends new data to Claude**: see
  [Learning from how you edit drafts](ai-drafts.md#learning-from-how-you-edit-drafts) and
  [Security](security.md#learning-from-your-edits).
- **Don't draft for this sender.** Two new tray items under **AI drafts** add the
  selected email's sender, or the sender's domain, to **Never draft for**. Undo it in
  Settings. Neither item needs consent, and your own address and your own domain are
  refused. See [Don't draft for this sender](ai-drafts.md#dont-draft-for-this-sender).
- **Consent text.** The consent dialog now names attachment text, related earlier emails
  and your edits.
- **Activity.** `Draft` events get `(attachments: 3 read, 1 not read)` when files were
  considered. `AI drafts: noted how you edited <n> sent drafts.`, and the style update
  line gains `and <k> edited drafts`.

### Fixes

- **Drafts and Deleted Items in other languages.** Clippy recognizes these folders by
  their role, so they are skipped for related mail, earlier attachments and the
  outdated-draft check in a non-English Outlook. A folder indexed before v0.1.1 under its
  translated name keeps its old entries until you add it again or rebuild the index. See
  [Drafts and Deleted Items in other languages](ai-drafts.md#drafts-and-deleted-items-in-other-languages).
- **Shared links come from the right text.** Links are read only from the text each
  person wrote, not from quoted replies or forwarded mail. Lines that start with `>`
  (an inline reply that keeps the quoted text) are skipped too.
- **More consumer mail providers.** Regional and other free mail domains (for example
  `hotmail.co.uk`, `outlook.de`, `yahoo.fr`, `ymail.com`, `mail.com`, `t-online.de`,
  `qq.com`, `yandex.ru`, `comcast.net`, `fastmail.com`) are not treated as your
  organization.
- **Forward headers in more languages.** Forwarded and quoted mail with Swedish
  (`Från:`, `Skickat:`), Polish (`Od:`, `Wysłano:`) and Japanese (`差出人:`, `送信日時:`)
  headers is recognized, so its text and links count as quoted, not as the sender's own.
- **Unnamed attachments.** An attachment Outlook gives no name at all (Clippy shows it as
  `attachment-<n>`) is skipped for AI drafts with the note `Clippy can't read this kind
  of file`.
- **Unreadable is not damaged.** An attachment that is neither a file nor an attached
  email now gets `Clippy can't read this kind of file` instead of `the file seems
  damaged`.
- **One slow PDF at a time.** A PDF that takes longer than 10 seconds is given up on,
  but its reading can't be stopped. While it still runs, other PDFs are skipped with the
  `it took too long` note, so slow PDFs can't pile up.
- **Attached emails without a file name** are named `<subject>.msg`. Older index entries
  without the `.msg` still match in `get_attachment`, `save_attachments` and
  `attachment_link`, and are still read for AI drafts.
- **Shared mailboxes without access to Drafts.** A shared mailbox where you can open
  the Inbox and Sent Items but not Drafts no longer makes folder lookups fail.
- **Two replies to one email.** When you send two replies to the same email that both
  began as AI drafts, each sent reply is now matched to its own draft, oldest first,
  for learning from edits.
- **Learn from how I edit Clippy's drafts** is greyed out in Settings whenever the
  writing-style controls are (no index yet), since it only works through the writing
  style.
- **Starting Clippy a second time** reliably opens Settings in the copy that is already
  running. Before, a second start right after another one could do nothing.

## v0.1.0

2026-11-15

- **Outdated AI drafts are re-checked.** When a newer message arrives in a thread where
  Clippy left an unsent AI draft, Clippy looks at the draft again. It keeps it if it is
  still right, replaces it with a fresh draft, or moves it to **Deleted Items** when no
  reply is needed any more. It only touches a draft that you haven't edited, opened or
  sent, and it never empties Deleted Items. The Activity window records each move. This
  is the one case where Clippy moves anything in your mailbox. See
  [Outdated drafts](ai-drafts.md#outdated-drafts).
- **New tray item: Rescan emails from the last 24 hours…** (AI drafts submenu). It goes
  through the last day of mail, drafts replies where one is needed and re-checks
  Clippy's drafts in those threads. It asks first, shows how many Claude calls it may
  use, stops at your daily limit, and turns into **Cancel rescan (d/t)** while it runs.
  See [Rescan](ai-drafts.md#rescan-emails-from-the-last-24-hours).
- **New setting: Update or remove my AI drafts when a thread moves on** (Settings, AI
  drafts, on by default). Turn it off to leave all AI drafts as they are. See
  [Settings](settings.md#ai-drafts).
- **Sent Items are indexed first.** On the first run (and after a rebuild), Clippy now
  indexes Sent Items before the Inbox, so your writing-style skill is built early and
  drafts sound like you sooner, without waiting for the whole Inbox.
- **Latest Opus by default.** AI drafts use the model `opus` (the newest Opus). This
  arrived in v0.0.9, below.
- **Clearer summaries.** The AI drafts line in Activity now also counts drafts that were
  updated, moved to Deleted Items or kept.
- **Docs.** The manual has new pages: [Settings](settings.md) lists every setting with
  its default, and [Activity](activity.md) lists the messages you can see there. The
  [Tray menu](tray.md) page now covers every item.
- **Index upgrade.** Clippy upgrades the index database to remember its own drafts. If
  you go back to an older version, it reports that the index is too new, and you rebuild
  it from the tray.

## v0.0.9

2026-11-15

- **AI drafts use the latest Opus.** The default model is now `opus`, which always means
  the newest Opus model. If you never changed the model, Clippy switches you over. A model
  you typed yourself stays as it is. Effort stays `medium`.
- **With an API key**, Clippy looks up the newest model of that family once a day and falls
  back to a known one if the lookup fails. **Check** shows which model `opus` means.
- **Your writing-style skill is visible.** If Clippy can't read your `my-email-style` skill,
  Activity and the log say so once, and again when it's back.

## v0.0.8

2026-11-14

- **Clippy never sends anything now.** `send_meeting_invite` and its confirmation
  dialog are gone. The new tool `create_meeting_draft` saves the meeting unsent in
  your calendar. You add the Zoom or Teams link and send it in Outlook. See
  [Meeting drafts](calendar.md#meeting-drafts) and
  [`create_meeting_draft`](tools.md#create_meeting_draft).
- Meeting drafts get the orange category **Clippy draft invite**. Clippy removes it
  once you have sent the meeting. Other categories stay.
- With `reply_to_id`, Claude also leaves a highlighted note in a reply draft in Drafts,
  so you don't forget to send the invite.
- New tray item **Draft invites (n)** lists your meeting drafts. Click one to open it
  in Outlook.
- New yellow **attention badge** in the top-right corner of the tray icon, with the
  number of draft invites. The tooltip says what needs your attention.
- Settings, Scheduling: **Meeting invites** is now **Draft only** or **Disabled**. The
  **Send** mode and the confirmation timeout are removed, and a saved **Send** loads
  as **Draft only**. The amber tray icon is gone.
- The writing-style skill's meeting section tells Claude Code to call
  `create_meeting_draft` when you pick one of the offered times. Unedited skills get
  it automatically at the next start.

## v0.0.7

2026-11-14

- Meeting times: `find_free_times` now ranks its suggestions by your calendar (times
  next to your meetings first, then next to tentative ones) and returns `offers` of
  exactly the meeting length plus a ready-to-paste `offer_text`, one option per line.
  New `offer_cet` option adds the time in CET and puts European office hours first,
  with the others under "Outside European office hours:".
- AI drafts offer meeting times: when an email asks for a meeting, the draft gets
  options from your calendar, computed by Clippy, not by the model. Two new settings,
  **Offer meeting times when an email asks for a meeting** and **Number of times to
  offer**. See [Meeting times](ai-drafts.md#meeting-times).
- The writing-style skill has a new section, "Offering meeting times", so Claude Code
  offers times the same way. Unedited skills get it automatically at the next start.
- New tool `email_stats`: counts mail by sender, domain, recipient, folder, month,
  week, weekday or hour in one call. Counts and names only.
- New tool `query_index`: one read-only `SELECT` over the views `mail`, `mail_fts` and
  `mail_attachments`, with full-text search and snippets. See
  [Tools reference](tools.md#email_stats) and
  [Security](security.md#statistics-and-sql-queries).
- AI drafts: an email Claude isn't confident enough about now shows a line in the
  Activity window with how to draft it anyway, and the pass summary counts
  "low confidence" separately.
- Privacy fix: the log no longer contains the text of tool error messages, which could
  quote search text or SQL back. Only the kind of error is logged.

## v0.0.6

2026-11-13

- Auto-update: the installed copy checks GitHub once a week and installs a newer
  full release at its next start. The download is checked against the release's
  SHA-256 and rolled back if the new version doesn't start. Set Settings, General,
  **Updates** to **Install automatically** (default), **Only tell me** or
  **Don't check**. See [Updates](updates.md).
- New **About Clippy's Revenge…** window in the tray menu: version, update status,
  **Check for updates**, **Update now** and links to the documentation and release
  notes.
- New balloons for a newer version, a finished update and a rollback.

## v0.0.5

2026-11-13

- AI drafts: Clippy can draft replies to new mail in your writing style with Claude
  Code or an Anthropic API key. Off by default, asks for consent, saves drafts only,
  never sends, and the model gets no tools. See [AI drafts](ai-drafts.md).
- Writing-style skill built from your own sent mail, saved as
  my-email-style in your Claude Code skills folder. Your edits are never
  overwritten automatically.
- New tray submenu **AI drafts** and a Settings tab with the same name.

## v0.0.2

Released as a full (latest) release, so the installer and
`releases/latest` links pick it up.

- The installer and the README use the `releases/latest` download.
- One-line install: paste `irm ... | iex` into PowerShell.
- `install.ps1 -WhatIf` downloads and verifies the release without installing.
- Never deletes email: this is now a documented hard rule, checked by a test that
  scans the source.
- Reconcile refuses mass deletes from the index when Outlook's ids don't match the
  index.

## v0.0.1

First release.

- Tray app with a local MCP server on `127.0.0.1`, protected by a bearer token.
- Local SQLite full-text index of your mailbox and shared mailboxes.
- Tools: `search_emails`, `get_message`, `get_attachment`, `save_attachments`,
  `create_draft`, `reply_draft`, `list_events`, `find_free_times`,
  `send_meeting_invite` and `index_status`.
- Tray menu, Settings and Activity windows, and a confirmation dialog for meeting
  invites.
- `install.ps1` installer and uninstaller.
