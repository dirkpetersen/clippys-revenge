# CLAUDE.md

Guidance for Claude Code in this repository.

## What this is

Clippy's Revenge: a Windows tray app (C#, .NET 10) that exposes classic
Outlook to Claude Code as an MCP server over `http://127.0.0.1:<port>/mcp`,
driving Outlook through COM. **`SPEC.md` is the source of truth.** If code
and spec disagree, the spec wins. Anything the spec doesn't list is out of
scope until it's added to the spec first.

The Python prototype at <https://github.com/dirkpetersen/outlook-mcp> is
reference material only.

## Hard rules — never relax these

- **Never send anything.** Clippy has no `.Send()` call. Mail drafts only
  `.Save()`; meetings are saved unsent in the calendar for the user to
  finish and send in Outlook. A test scans `src/` for `.Send(` (SPEC §1.4,
  §22).
- **Never delete email.** The app never calls `Delete`, `PermanentDelete`
  or `EmptyDeletedItems` on Outlook items or folders, and never moves
  existing mail, with two exceptions: the `.Move(` that puts a reply draft
  Clippy just created into Drafts (`OutlookMail.Reply.cs`), and (from M16,
  user-approved 2026-11-15) the one `.Move(` in
  `OutlookMail.ObsoleteDraft.cs` that puts an outdated AI draft of
  Clippy's own into that mailbox's Deleted Items. That move is allowed
  only for a draft that carries `ClippyDraft = ai`, was created by
  automatic drafting or a rescan and recorded with its fingerprint, is
  unchanged since Clippy saved it (same fingerprint), is unsent, still in
  Drafts and not open in an Inspector or inline reply, in a thread where a
  newer message arrived and the user hasn't replied. The checks run in the
  same COM call right before the move (SPEC §23.5). Nothing is ever
  permanently deleted and Deleted Items is never emptied. Removing rows
  from Clippy's own SQLite index is allowed: that's a catalogue, not mail.
  A test scans the source for this (SPEC §23.10). (Only the live test
  suite deletes items, and only the ones it created in that run.)
- **Never launch Outlook.** Attach with `GetActiveObject` only. No
  `new Outlook.Application()`, `Activator.CreateInstance` or
  `CoCreateInstance`. The tray's **Start Outlook** item is the one exception
  (SPEC §4).
- **Reply subjects start with `Re:: `** (double colon) via
  `ReplySubject.Normalize`. This is intentional. Don't "fix" it.
- **No Graph API**, no Entra app registrations, no OAuth.
- **Never touch Claude credentials** (AI drafting, SPEC §1.10, §19).
  Clippy never reads Claude Code's stored credentials (OAuth tokens,
  `.credentials.json`, the credential store), never calls any API with
  them, and never offers a claude.ai sign-in inside Clippy. It runs the
  user's own `claude` CLI headless (never with `--bare`, never through a
  shell), or uses an Anthropic API key the user typed in (DPAPI-stored)
  or set in the `ANTHROPIC_API_KEY` environment variable (read per call,
  never stored without the user's click, never logged; user-approved
  2026-11-28, SPEC §28). The CLI child process never receives
  `ANTHROPIC_API_KEY`. Clippy may open a visible terminal running the
  user's `claude` for sign-in, or Anthropic's official installer; it
  never sees the sign-in. Sign-in state comes only from `claude auth status --json`. AI output
  only ever becomes a saved reply draft; the model gets no tools. A test
  scans the source for this.
- **Attachment content never enters the index.** Only file names.
- **Localhost-only and token-gated.** Bind `IPAddress.Loopback` only, keep
  `BearerAuth` with a constant-time compare, reject requests with an `Origin`
  header, and never log the token.
- **Every file path from a tool goes through `PathPolicy`.**
- **No WSL interop dependency.** WSL talks to the app over TCP only.
- **Stay small:** one app project, one Core library, one test project. All
  logic that doesn't need COM, the registry or WinForms goes in Core.

## Layout

```
src/ClippysRevenge.Core/    net10.0, pure logic, tested on Linux too
src/ClippysRevenge.App/     net10.0-windows WinExe: COM, tray, Kestrel host
tests/ClippysRevenge.Core.Tests/
manual/                     user docs site (Zensical), published to gh-pages by .github/workflows/docs.yml
zensical.toml               docs site config (docs_dir = manual, output site/ is gitignored)
docs/PLAN.md                milestones and the task checklist the loop works from
docs/QUESTIONS.md           open questions for the user (the loop writes here)
docs/briefs/                architect briefs, one per task
integrations/teams/         Teams chat forwarder (Power Automate + Outlook rule), a
                            companion the user deploys by hand, not part of the app (SPEC §30)
```

## Commands

```bash
dotnet build -c Release
dotnet test -c Release --filter "live!=outlook&live!=claude"      # what CI runs
dotnet test tests/ClippysRevenge.Core.Tests          # Core only (also works in WSL)
dotnet publish src/ClippysRevenge.App -c Release -r win-x64 --self-contained \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

**User docs** (`manual/`, not `docs/`, which is internal):
`pip install zensical==0.1.1`, then `zensical serve` to preview or
`zensical build --clean --strict` to check. Docs must match `SPEC.md`.

**Live Outlook tests** (`[Trait("live","outlook")]`) touch the user's real
mailbox (they create drafts and an unsent meeting via
`create_meeting_draft`). Run them only when the user asks, with
`CLIPPY_LIVE=1` set. They must never send anything.

## Version and release

`<Version>` in `Directory.Build.props` is the product version. Every push
to `main` releases `v<Version>` if that tag doesn't exist yet (see
`.github/workflows/release.yml`). So **never push to `main` directly**.
Work happens on `dev` and lands through a PR.

Standing rule from the user (2026-11-13):
- **Don't wait for the user to merge.** When CI on the PR is green, merge it
  (`gh pr merge --merge`).
- **Every merge ships a release.** Bump `<Version>` in that PR so the merge
  publishes `v<Version>` as the latest full release. Versions with a `-suffix`
  become pre-releases.
- **Retention is automatic.** The `prune` job in `release.yml` keeps the
  newest 3 releases. If all 3 are younger than 3 days, it also keeps the
  newest release that is 3 days old or older. If no release is that old, it
  deletes nothing. Every other release is deleted together with its tag.

## Agent roles

Defined in `.claude/agents/`:

| Agent | Model | Job |
|---|---|---|
| `architect` | Opus | Turns a `docs/PLAN.md` task into a brief in `docs/briefs/`: files, types, signatures, test cases, spec references. Owns `SPEC.md`, but hard rules change only with user approval. Writes no product code. |
| `coder` | Sonnet | Implements exactly one brief, with tests. Builds and tests before handing back. Doesn't edit `SPEC.md`. |
| `reviewer` | Opus, medium effort | Runs **once per milestone**, over the milestone's whole commit range, against the briefs, `SPEC.md` and the hard rules. Read-only. Returns blocking and non-blocking findings, which the coder fixes in one more commit. |

Each task in `docs/PLAN.md` carries an `{arch:brief}` or `{arch:skip}`
tag. `arch:skip` tasks go straight to the coder, which works from the
task line and the SPEC sections it cites.

The loop that ties them together is `/dev-cycle` (`.claude/commands/dev-cycle.md`).
Run it once, or repeatedly with `/loop /dev-cycle`.

## Conventions

- C#: file-scoped namespaces, `Nullable` on, warnings are errors, `async`
  all the way, no `.Result`/`.Wait()` outside the COM worker.
- COM objects from enumerations are released with `Marshal.ReleaseComObject`
  inside the loop.
- Tool errors are `McpException`s with a message the model can act on.
- Tests use xUnit. Core tests must not need Windows unless marked
  `[Trait("os","windows")]`.
- Commits: `M<milestone>.<task>: <summary>`, small, one task per commit.
