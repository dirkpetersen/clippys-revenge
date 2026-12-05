# Teams integration

Clippy works on your Outlook mailbox. To give it your **Teams chats** too, forward
them into Outlook. Claude Code can then search chats and email from one place.

```
Teams chat message ──► Power Automate flow ──► email to you, subject "<sender> [Teams]"
                                                        │
                              Outlook server-side rule ◄┘  subject contains "[Teams]"
                                                        │
                                                        ▼
                                  Outlook folder "Teams" ──► Clippy's index
```

The forwarding is a small **companion** in the Clippy repository,
[`integrations/teams`](https://github.com/dirkpetersen/clippys-revenge/tree/main/integrations/teams).
It runs in your own Power Automate account and is set up once by a script. Clippy itself
has no Teams code and doesn't change.

!!! note "Why not read Teams directly?"
    Reading chats through Microsoft Graph needs permissions (`Chat.Read`) that most
    organizations only grant with admin approval, and Clippy never uses Graph or OAuth.
    The Power Automate Teams and Outlook connectors are normally already approved, so
    they do the Teams side, in your account, outside Clippy.

## What you get

- **Every new chat message** in a chat you're in (1:1, group and meeting chats with at
  most 25 members) arrives as an email `<sender> [Teams]`. It shows the sender, the sent
  time, an **Open in Teams** link and the message.
- **Optional history:** a one-time copy of the last 90 days of chats, subject
  `<chat name> - <sender> [Teams]`.
- An Outlook rule files all of it into a top-level **Teams** folder, even when Outlook is
  closed.

## Set it up

You need:

- classic Outlook, **running**;
- the [Power Platform CLI](https://aka.ms/PowerPlatformCLI) (`pac`), version 2 or newer;
- a Microsoft 365 work account with Power Automate (standard connectors). Your
  organization's data policy must allow Teams and Office 365 Outlook together. Both are
  standard connectors and usually are.

1. **Get the files.** Clone the repository, or download it from GitHub and open the
   `integrations\teams` folder.
2. **Sign in to pac:**
    ```powershell
    pac auth create      # browser sign-in with your work account
    pac env who          # the environment, normally "<Org> (default)"
    ```
3. **Create two connections** at <https://make.powerautomate.com>, in the same
   environment: **Connections → + New connection → Microsoft Teams**, then
   **Office 365 Outlook**. Sign in to each.
4. **Deploy:**
    ```powershell
    cd integrations\teams
    .\Deploy-TeamsChatForwarder.ps1              # forwarder + Outlook rule
    .\Deploy-TeamsChatForwarder.ps1 -Backfill    # same, plus 90 days of history (run once)
    ```
    If scripts are blocked, run
    `powershell -ExecutionPolicy Bypass -File .\Deploy-TeamsChatForwarder.ps1`.
5. **Test:** post a message in a small chat. Within a minute or two a
   `<your name> [Teams]` email shows up in the **Teams** folder.
6. **Add the folder to Clippy:** tray → **Settings → Index**, tick **Teams** in the
   folder tree and click **OK**. The next sync indexes it (see [Indexing](indexing.md)).

All script options, how to change the flows and how to remove everything are in the
[companion README](https://github.com/dirkpetersen/clippys-revenge/blob/main/integrations/teams/README.md).

## Using it with Claude Code

Teams chats are ordinary emails in the index, so the normal [tools](tools.md) work:

- `search_emails` with `folder="Teams"` searches chats only; without a folder it searches
  chats and email together.
- `get_message` reads a chat message, including its **Open in Teams** link.
- `email_stats` and `query_index` count chats like any folder.

**Find the chat author by subject, not sender.** The flow sends every chat email from
your own address, so the `sender` filter (and `email_stats` by sender) only ever sees
you. The author is in the subject, `<sender> [Teams]`, and in the body. Claude should
use `subject="Alex"` or a `query`. See [search_emails](tools.md#search_emails).

Examples you can ask Claude:

- "What did Alex say about the budget, in Teams or email, this week?"
- "Summarize my Teams chats from yesterday."

**AI drafts ignore Teams mail.** Automatic drafting only looks at the Inbox, and these
emails come from your own address. Clippy never replies in Teams.

## Limits

- **One email per chat message.** Busy chats make a lot of mail; deploy with a lower
  `-MaxMembers` to skip bigger chats.
- **Your own messages** are forwarded too.
- **Edits and deletions** in Teams aren't reflected; the first version is kept.
- **Channel posts** aren't included, only chats.
- **Files and images** come through as links or placeholders, not attachments.
- **History is dated the day it was copied.** The original time is in the email body.
- **The live forwarder's subject has the sender, not the chat name** (Teams doesn't
  provide it to the flow). History emails include the chat name.
- **Each person deploys their own copy.** The Teams trigger works for one user per flow.

## Privacy

Chat text goes from Teams to your own mailbox through Microsoft's Power Automate, inside
your Microsoft 365 account. From there Clippy treats it like your email: it stays in the
local index on your PC (see [Security and privacy](security.md)).
