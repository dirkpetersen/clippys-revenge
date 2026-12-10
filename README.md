<p align="center">
  <img src="docs/assets/logo.svg" alt="Clippy's Revenge: a paperclip wrestling an envelope" width="300">
</p>

<h1 align="center">Clippy's Revenge</h1>

<p align="center"><b>Your classic Outlook, as a local MCP server for Claude Code. No cloud, no Graph, no OAuth.</b></p>

<p align="center">
  <a href="https://github.com/dirkpetersen/clippys-revenge/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/dirkpetersen/clippys-revenge/actions/workflows/ci.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/dirkpetersen/clippys-revenge/releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/dirkpetersen/clippys-revenge?sort=semver&label=release"></a>
  <a href="https://github.com/dirkpetersen/clippys-revenge/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/dirkpetersen/clippys-revenge/total?label=downloads"></a>
  <a href="https://dirkpetersen.github.io/clippys-revenge/"><img alt="Documentation" src="https://img.shields.io/badge/docs-dirkpetersen.github.io-0F6CBD"></a>
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/github/license/dirkpetersen/clippys-revenge"></a>
  <br>
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white">
  <img alt="Windows 11" src="https://img.shields.io/badge/platform-Windows%2011-0078D4">
  <img alt="Classic Outlook via COM" src="https://img.shields.io/badge/Outlook-classic%20(COM)-0F6CBD">
  <img alt="MCP server" src="https://img.shields.io/badge/MCP-streamable%20HTTP-6E56CF">
  <img alt="Works from WSL" src="https://img.shields.io/badge/works%20from-WSL-E95420?logo=ubuntu&logoColor=white">
  <br>
  <img alt="Never sends anything" src="https://img.shields.io/badge/never-sends%20anything-2EA043">
  <img alt="Never deletes email" src="https://img.shields.io/badge/never-deletes%20email-2EA043">
  <img alt="Localhost only" src="https://img.shields.io/badge/network-localhost%20only-2EA043">
  <a href="https://github.com/dirkpetersen/clippys-revenge/commits/main"><img alt="Last commit" src="https://img.shields.io/github/last-commit/dirkpetersen/clippys-revenge"></a>
</p>

---

A fast Outlook MCP server that works without the cloud. It is a Windows tray
app that drives your **classic Outlook** desktop client through COM, keeps a
local full-text index of your mail, and exposes search, drafts, calendar and
free/busy to Claude Code (including Claude Code running in WSL) over
`http://127.0.0.1:<port>/mcp`.

No Microsoft Graph, no Entra app registration, no OAuth. If Outlook can open
it, Clippy can use it. `SPEC.md` is the source of truth for behavior.
User documentation: <https://dirkpetersen.github.io/clippys-revenge/>.

## AI drafts (optional)

Turn on [AI drafts](https://dirkpetersen.github.io/clippys-revenge/ai-drafts/) and Clippy writes reply drafts to new mail in your own style, using an Anthropic API key (saved in Clippy or in `ANTHROPIC_API_KEY`) or your signed-in Claude Code. A setup window opens on the first run (when AI drafting could be set up) and from the tray (**AI drafts**, **Set up AI…**). The default model is the latest Opus. Off by default, asks for consent, saves drafts only (never sends), and the model gets no tools. When an email asks for a meeting, the draft offers free times that Clippy picks from your calendar.

- **Outdated drafts.** When a newer message arrives in a thread where Clippy left an unsent AI draft, Clippy re-checks it: it keeps the draft, replaces it, or moves it to **Deleted Items** when no reply is needed any more. It only does this for a draft you haven't edited, opened or sent, and never empties Deleted Items. Turn it off with **Update or remove my AI drafts when a thread moves on** in Settings. See [Outdated drafts](https://dirkpetersen.github.io/clippys-revenge/ai-drafts/#outdated-drafts).
- **Rescan.** Tray, **AI drafts**, **Rescan emails from the last 24 hours…** drafts replies for the last day of mail, with a confirmation, a daily limit and **Cancel rescan**.
- **Writing style.** Built from your Sent Items, which Clippy indexes before the Inbox, so it is ready early.
- **Facts about you.** Tray, **AI drafts**, **Edit my facts…** opens a skill file (`%USERPROFILE%\.claude\skills\my-email-context\SKILL.md`) with your Zoom link, office hours, standard answers, who people are and how you want replies written. Clippy adds it to every draft request. See [Facts about you](https://dirkpetersen.github.io/clippys-revenge/ai-drafts/#facts-about-you).
- **Related earlier mail.** Up to 5 related earlier emails from the same mailbox go with each draft request so replies fit the history. On by default; **Include related earlier emails** in Settings turns it off. See [Related earlier mail](https://dirkpetersen.github.io/clippys-revenge/ai-drafts/#related-earlier-mail).
- **Reason line.** Each AI draft starts with a yellow `Clippy: …` line saying why it was drafted. Delete it before sending. See [The reason line](https://dirkpetersen.github.io/clippys-revenge/ai-drafts/#the-reason-line).
- **Attachments and shared files.** Drafts use what attachments say. Clippy reads the text of PDF, Word, Excel, PowerPoint, text, HTML and `.eml` attachments and attached emails of the email and its thread (up to 20 files and 40,000 characters per draft), and of OneDrive/SharePoint files linked in them that are already synced to your PC (only links from you or your own organization, nothing fetched from the network), and sends it to Claude for that one draft. Nothing is stored. Files it couldn't read get a yellow note at the top. On by default; **Read attachments and synced shared files for drafts** in Settings turns it off. See [Attachments and shared files](https://dirkpetersen.github.io/clippys-revenge/ai-drafts/#attachments-and-shared-files).
- **Token tally.** A greyed `Today: 18 AI calls, ~210k tokens (in 190k / out 20k)` line in the tray's AI drafts menu and in Activity. See [Token tally](https://dirkpetersen.github.io/clippys-revenge/ai-drafts/#token-tally).
- **Don't draft for this sender.** Two tray items add the selected email's sender or domain to **Never draft for**; undo it by deleting the line in Settings. See [Don't draft for this sender](https://dirkpetersen.github.io/clippys-revenge/ai-drafts/#dont-draft-for-this-sender).
- **Learning from your edits.** When you send a reply that began as an AI draft, Clippy keeps a redacted draft/sent pair in its local index (newest 20 with text, purged after 30 to 90 days; drafts that used attachment text are never kept). With the weekly writing-style update, up to 20 pairs (at least 3 needed) go to Claude, which adds an "Edits I usually make to drafts" section to your style. On by default; **Learn from how I edit Clippy's drafts** in Settings turns it off. See [Learning from how you edit drafts](https://dirkpetersen.github.io/clippys-revenge/ai-drafts/#learning-from-how-you-edit-drafts).

More in the manual: [tray menu](https://dirkpetersen.github.io/clippys-revenge/tray/), [every setting](https://dirkpetersen.github.io/clippys-revenge/settings/) and [Activity messages](https://dirkpetersen.github.io/clippys-revenge/activity/).

## Teams integration (optional)

To give Claude your Teams chats as well as your email, forward them into Outlook. The companion in [`integrations/teams`](integrations/teams/) deploys a Power Automate flow (in your own Microsoft 365 account) that emails each new chat message to you as `<sender> [Teams]`, plus an Outlook rule that files them into a **Teams** folder. Add that folder under **Settings → Index** and Clippy searches chats and email together. Clippy itself has no Teams code, no Graph and no OAuth. See [Teams integration](https://dirkpetersen.github.io/clippys-revenge/teams/).

## Updates

The installed copy checks GitHub once a week and installs a newer release at its next start, with a SHA-256 check and automatic rollback. Choose **Install automatically**, **Only tell me** or **Don't check** in Settings. See [Updates](https://dirkpetersen.github.io/clippys-revenge/updates/).

## Install

Requirements: Windows 11 with classic Outlook (not the new Outlook), signed in.
An Exchange / Microsoft 365 mailbox is required (IMAP/POP-only profiles aren't supported).

Paste this into PowerShell (no admin needed):

```powershell
irm https://github.com/dirkpetersen/clippys-revenge/releases/latest/download/install.ps1 | iex
```

It downloads the latest release, checks `ClippysRevenge.exe` against the
release's `SHA256SUMS.txt`, installs it and starts it. Run the same line
again to update.

<details>
<summary>Other ways to install</summary>

Preview what it would do, without changing anything:

```powershell
& ([scriptblock]::Create((irm https://github.com/dirkpetersen/clippys-revenge/releases/latest/download/install.ps1))) -WhatIf
```

Or download `install.ps1` from the
[latest release](https://github.com/dirkpetersen/clippys-revenge/releases/latest) and run it:

```powershell
.\install.ps1                                # same as the one-liner
.\install.ps1 -Source .\ClippysRevenge.exe   # install a local build instead
```

</details>

This copies `ClippysRevenge.exe` to `%LOCALAPPDATA%\Programs\ClippysRevenge\`,
creates a Start menu shortcut and starts the app. You can also just download
`ClippysRevenge.exe` from the release and run it. The exe is not code-signed
yet, so SmartScreen warns on first launch.

Uninstall:

```powershell
& ([scriptblock]::Create((irm https://github.com/dirkpetersen/clippys-revenge/releases/latest/download/install.ps1))) -Uninstall
```

It stops the app and removes the exe,
the shortcut and the "Start with Windows" entry, then asks whether to delete
your settings, token, index and logs. Add `-Purge` to delete them without
asking.

## First run

1. The app creates its data folders, an auth token and default settings, and
   registers itself to start with Windows.
2. Right-click the paperclip in the tray and choose **Copy "claude mcp add"
   command**. It copies:
   ```
   claude mcp add --scope user --transport http clippy http://127.0.0.1:8765/mcp --header "Authorization: Bearer <token>"
   ```
3. Paste it in a terminal where Claude Code runs (Windows or WSL).
4. The **Set up AI drafts** window opens on the first run. It asks for an Anthropic API key first and, only if you decline, helps you install and sign in to Claude Code. Later: tray, **AI drafts**, **Set up AI…**.

Clippy attaches to a running Outlook and never starts it by itself. If
Outlook isn't running, indexing waits. The tray's **Start Outlook** item
(shown only then) is the one place that starts it. Other tray items: Sync
now, Pause indexing, Rebuild index, Shared mailboxes, AI drafts, Draft invites,
Copy auth token, Regenerate auth token, Activity, Settings, Open log folder,
Open data folder, About, Start with Windows and Exit. Every item is
explained in the [tray menu reference](https://dirkpetersen.github.io/clippys-revenge/tray/).

## WSL setup

In WSL2's default NAT mode, WSL cannot reach the Windows host's `127.0.0.1`.
Use mirrored networking (Windows 11 22H2 or later). In
`%USERPROFILE%\.wslconfig`:

```ini
[wsl2]
networkingMode=mirrored
```

Then run `wsl --shutdown` in Windows and reopen your WSL shell. Check from
WSL:

```bash
curl -i -X POST http://127.0.0.1:8765/mcp     # expect: 401 Unauthorized
```

The app listens on `127.0.0.1` only. It does not bind to the WSL virtual
adapter, and there is no WSL interop dependency: WSL talks to it over TCP.

Claude Code in WSL, a sandbox or on another computer gets attachments with
`attachment_link`: Clippy's server instructions tell it so, and the `curl` command it
gets reads the token from Claude Code's own config, so there is nothing to set up.
Only if a download answers `401` (no `claude` in that shell, or Clippy added under
another name), press **Copy WSL token line** in Settings, Connection and add the
copied `export CLIPPY_TOKEN=<token>` line to `~/.bashrc`; the download's note says
so. Details: [Connect](https://dirkpetersen.github.io/clippys-revenge/connect/#set-clippy_token-for-downloads).
To attach a file from there, Claude uses `upload_link` the same way: it uploads the
file with `curl`, then attaches it to a draft.

## Tools

Tool names are snake_case. `mailbox` is optional (empty = your own mailbox, or
a configured shared mailbox's address; search tools also accept `all`).

| Tool | What it does |
|---|---|
| `search_emails` | Full-text and filtered search over the local index (sender, recipient, subject, folder, dates, attachments, unread, mailbox), newest first |
| `get_message` | Full message by id, fetched live from Outlook |
| `get_attachment` | Saves one attachment to a permitted folder, returns its path |
| `save_attachments` | Saves the attachments of all messages matching a search |
| `attachment_link` | One-time download link for one attachment (10 minutes, one download, up to 100 MB), plus the `curl` command that saves it in the shell's current folder. The command tries the token in Claude Code's config, then `CLIPPY_TOKEN`. The tool for WSL, sandboxes and other computers, and for reading an attachment's content. The file content never goes through the model |
| `upload_link` | One-time upload link (10 minutes, one upload, up to 25 MB) and the `curl` command that sends a file from the shell to your PC, so Claude can attach it to a draft from WSL, a sandbox or another computer |
| `create_draft` | Saves a new draft (never sends), with signature and attachments |
| `reply_draft` | Saves a reply or reply-all draft (never sends), optionally with attachments |
| `list_events` | Calendar events in a date range |
| `find_free_times` | Free/busy based meeting slot suggestions for you and others, ranked by your calendar, with ready-to-paste options spread over days, also shown in the time zones of people outside your organization (learned locally, no online lookup) |
| `set_domain_time_zone` | Remembers the time zone of an email domain outside your organization, when Clippy has it wrong or missing |
| `create_meeting_draft` | Saves a meeting unsent in your calendar; you add the Teams or Zoom link and send it from Outlook |
| `index_status` | Index size, sync state and last sync time per mailbox |
| `email_stats` | Counts mail grouped by sender, domain, recipient, folder, month, week, weekday or hour (counts and names only) |
| `query_index` | One read-only SELECT over the views `mail`, `mail_fts` and `mail_attachments`, with full-text search and snippets, and over six `clippy_*` views of Clippy's own AI drafting records (numbers and outcomes only) |
| `explain_draft_decision` | What AI drafting did with one email and why (drafted, no reply needed, low confidence, skipped by a rule, failed, not seen yet). Reads Clippy's local records only, never mail text |
| `clippy_health` | How Clippy is doing: version, uptime, Outlook connection, sync per mailbox, last drafting pass, AI usage and prompt-cache use, recent warnings. No mail text |

## Security model

- **Localhost only.** Kestrel binds `127.0.0.1` and nothing else.
- **Bearer token.** Every request needs `Authorization: Bearer <token>`,
  compared in constant time. The token is stored DPAPI-encrypted for your
  Windows user (`%APPDATA%\ClippysRevenge\token.bin`), never in
  `settings.json` and never in logs. Regenerate it from the tray any time.
- **Browsers are blocked.** Any request with an `Origin` header gets a 401,
  so web pages cannot call the server. The 401 has no `WWW-Authenticate`
  header, so MCP clients don't start OAuth.
- **Never sends anything.** Mail tools only save drafts, and
  `create_meeting_draft` saves the meeting unsent in your calendar (or is
  off, `Disabled`). You add the Teams or Zoom link and send it from
  Outlook. Clippy has no send call at all. Unsent meetings get the orange
  category `Clippy draft invite`, are listed under **Draft invites** in the tray and show
  as a yellow badge on the tray icon until you send them.
- **Never deletes email.** Clippy never calls delete and never empties Deleted
  Items. It never moves your mail. The one exception is its own outdated, unedited AI
  drafts (see above), which go to Deleted Items and can be dragged back.
- **Attachments' content is never indexed or stored.** Only file names are stored. For AI drafts the text of attachments and synced shared files is read in memory, sent to Claude for that one draft, and never written anywhere (Outlook attachments pass through the private folder `%LOCALAPPDATA%\ClippysRevenge\ai-files\` and are deleted at once).
- **Download links need two secrets.** `GET /files/<link token>` needs your
  bearer token and the single-use link token. The copy sits in a folder only your
  user can read (`%LOCALAPPDATA%\ClippysRevenge\links\`) and is deleted after the
  download, on expiry and at app start. Tokens are masked in logs.
- **File access is restricted by `PathPolicy`.** Every path a tool reads or
  writes must be inside an allowed folder: the attachment folder
  (`%USERPROFILE%\Downloads\Clippy's Revenge` by default, always allowed) and
  `%USERPROFILE%\Documents`, plus whatever you add in Settings. `..`, UNC,
  `\\?\`, alternate data streams and junction escapes are refused. This blocks
  prompt-injected writes to places like Startup folders.

### Index at rest

The index is one SQLite database per mailbox under `%LOCALAPPDATA%\ClippysRevenge\`
(`index.db`, and `index-<smtp>.db` for shared mailboxes). It holds message
bodies in plain text, like Outlook's own OST cache. It is protected by your
user profile's ACLs and by disk encryption: **turn on BitLocker**. There is
no extra encryption layer.

| What | Where |
|---|---|
| Settings, token | `%APPDATA%\ClippysRevenge\` |
| Index, logs (7 days) | `%LOCALAPPDATA%\ClippysRevenge\` |
| Attachment exports | `%USERPROFILE%\Downloads\Clippy's Revenge` |

## Shared mailboxes

Mailboxes mounted in your Outlook profile appear under tray menu **Shared
mailboxes**. Checking one starts indexing it into its own index file;
unchecking asks whether to delete that index. Tools reach it with
`mailbox="<the shared mailbox's address>"`, or search all of them with `mailbox="all"`.

## Troubleshooting

- **"Outlook is not running"** in the tray: start classic Outlook (or use the
  tray's **Start Outlook**). Indexing resumes by itself.
- **Outlook is open but Clippy says it isn't running**: run both at the same
  elevation (neither as administrator). It must be classic Outlook, not "new
  Outlook". After an Outlook restart, click into the Outlook window and then
  another window, or wait a minute; otherwise restart Outlook. Clippy
  re-attaches by itself.
- **Outlook not responding** (a dialog is open, or it is busy): Clippy times
  out COM calls instead of hanging; close the dialog and retry.
- **401 from curl or Claude**: wrong or regenerated token. Copy the command
  from the tray again. Check the port in Settings → Connection too.
- **WSL can't connect**: check `.wslconfig` mirrored networking and that you
  ran `wsl --shutdown`.
- **Logs:** tray → **Open log folder** (`%LOCALAPPDATA%\ClippysRevenge\logs`).

## Build from source

```bash
dotnet build -c Release
dotnet test -c Release --filter "live!=outlook&live!=claude"      # what CI runs
dotnet test tests/ClippysRevenge.Core.Tests          # Core only (also works in WSL)
dotnet publish src/ClippysRevenge.App -c Release -r win-x64 --self-contained \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Live Outlook tests (`[Trait("live","outlook")]`) touch your real mailbox and
run only with `CLIPPY_LIVE=1`. See `CLAUDE.md` for the project rules.

## License

See `LICENSE`.
