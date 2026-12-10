# Teams Chat Forwarder

Copies Microsoft Teams chat messages into an Outlook folder named **`Teams`**, so chats can be searched, archived and read alongside your email.

```
Teams chat message ──► Power Automate flow ──► email to you, subject "<sender> [Teams]"
                                                        │
                              Outlook server-side rule ◄┘  subject contains "[Teams]"
                                                        │
                                                        ▼
                                              Outlook folder "Teams"
```

It is deployed as a Power Platform **solution** with the Power Platform CLI (`pac`). The Outlook rule is created through classic Outlook. All of it is done by one script, `Deploy-TeamsChatForwarder.ps1`.

**With Clippy's Revenge:** once chats land in the `Teams` folder, add that folder under **Settings → Index**, and Clippy's tools search Teams chats together with your email. Clippy itself never talks to Teams: this companion runs in your own Power Automate account and is deployed separately. User guide: [Teams integration](https://dirkpetersen.github.io/clippys-revenge/teams/) (SPEC §30).

## What gets deployed

| Component | What it does |
|---|---|
| **Teams chat forwarder** (cloud flow) | Fires on every new message in **any chat you are in**: 1:1, group and meeting chats. It skips chats with more than 25 members (`-MaxMembers`) and system events such as "meeting started". It emails you `<sender> [Teams]` with the sent time, an *Open in Teams* link and the message text. |
| **Teams chat backfill (run once)** (cloud flow) | Optional one-time copy of chat **history** for the last 90 days (`-BackfillDays`), with the same 25-member limit. The subject is `<chat name> - <sender> [Teams]` and the body says *Copied from Teams chat history*. It is deployed **switched off** unless you pass `-Backfill`. |
| **Connection references** | `dp_sharedteams_chatforwarder` (Microsoft Teams) and `dp_sharedoffice365_chatforwarder` (Office 365 Outlook), bound to your own connections. |
| **Outlook rule** `Teams chats -> Teams folder` | A server-side rule: subject contains `[Teams]` → move to `Teams`, then stop processing more rules. It works even when Outlook is closed. |

### Why it is built this way

- **No admin consent needed.** Reading chats through Microsoft Graph PowerShell (`Chat.Read`, `Mail.ReadWrite`) requires tenant admin approval at most universities. The Power Automate Teams and Outlook connectors are already approved, so all Teams access goes through them.
- **Email plus a rule, not a direct folder write.** The Outlook connector can send mail but can't create an item directly in a folder, so the rule does the filing.
- **Backfilled mail is dated the day it was copied.** The original send time is shown in the body. Keeping the original date would need the Graph `Mail.ReadWrite` permission.

## Prerequisites

1. **Windows** with **classic Outlook** (desktop) set up for your mailbox and **running** (the script attaches to it and never starts it). The script uses Outlook's COM interface to create the folder and rule. The "new Outlook" app has no COM interface; in that case see [Creating the rule by hand](#creating-the-rule-by-hand).
2. **Power Platform CLI** (`pac`), version 2.x or newer: <https://aka.ms/PowerPlatformCLI>.
   ```powershell
   pac help        # prints the version
   ```
3. A Power Automate licence that includes standard connectors. Microsoft 365 work and school accounts normally include this.
4. Your organization's data loss prevention (DLP) policy must allow Microsoft Teams and Office 365 Outlook to be used together. They are both standard Microsoft 365 connectors and are usually in the same group.

## Setup

### 1. Sign in with pac

```powershell
pac auth create                 # browser sign-in with your work account
pac env who                     # check the environment, normally "<Org> (default)"
```

To target another environment, use `pac env select --environment <url-or-id>`, or pass `-Environment` to the script.

### 2. Create the two connections (one time, in the browser)

pac can't create connections that need an interactive OAuth sign-in, so create them yourself:

1. Open <https://make.powerautomate.com> and select **the same environment** as `pac env who` (top right).
2. Go to **Connections** → **+ New connection** → **Microsoft Teams** → **Create** and sign in.
3. Go to **+ New connection** → **Office 365 Outlook** → **Create** and sign in.

Check from PowerShell:

```powershell
pac connection list     # needs a shared-teams-… row and a shared-office365-… row, both "Connected"
```

### 3. Deploy

```powershell
cd integrations\teams
.\Deploy-TeamsChatForwarder.ps1                 # forwarder + Outlook rule
```

To also copy the last 90 days of chat history once:

```powershell
.\Deploy-TeamsChatForwarder.ps1 -Backfill       # starts ~5 minutes after import
```

If script execution is blocked, run `powershell -ExecutionPolicy Bypass -File .\Deploy-TeamsChatForwarder.ps1`.

The script:
1. Checks for `pac`, your pac sign-in, and both connections. If a connection is missing it stops and explains what to create.
2. Detects your address from Outlook, unless you pass `-Recipient`.
3. Fills in the flow templates from `src\` into `out\build\` and checks that the JSON is valid.
4. Runs `pac solution pack` to build `out\TeamsChatForwarder.zip`.
5. Writes `out\settings.json`, which binds the connection references to your connections, then runs `pac solution import` and turns the flows on.
6. Creates the `Teams` folder if it is missing, and creates the rule if it isn't already there.

### 4. Test

Post a message in any small Teams chat. Within a minute or two `<your name> [Teams]` should show up in the **Teams** folder.

If nothing arrives, open <https://make.powerautomate.com> → **Solutions** → **TeamsChatForwarder** → **Teams chat forwarder** and check that it is **On**, then open its **Run history**. Power Automate keeps 28 days of runs.

## Parameters

| Parameter | Default | Meaning |
|---|---|---|
| `-Recipient` | Primary SMTP address of the Outlook profile | Where the flows send mail. It must be your own mailbox for the rule to apply. |
| `-MaxMembers` | `25` | Chats with more members than this are skipped by both flows. |
| `-Backfill` | off | Turn on the history flow and have it fire once, ~5 minutes after import. |
| `-BackfillDays` | `90` | How far back the backfill goes. |
| `-TimeZone` | `Pacific Standard Time` | Windows time zone ID used for the *Sent* time in backfilled mail. |
| `-FolderName` | `Teams` | Top-level Outlook folder used by the rule. |
| `-Environment` | pac profile's environment | Power Platform environment URL or ID. |
| `-PackOnly` | off | Only build and validate the zip. Nothing is imported and Outlook isn't touched. |
| `-SkipOutlookRule` | off | Deploy the flows but don't create the folder or rule. |

## Running it again and making changes

- **Updating is safe.** Run the script again after changing a template or parameter. The import overwrites both flows, and an existing rule or folder is left as it is.
- **Run `-Backfill` only once.** Every `-Backfill` deployment copies the history again, which creates duplicates. A deployment without `-Backfill` switches the backfill flow back off.
- **How the run-once backfill works:** it has a daily recurrence trigger that starts 5 minutes after import, and its first step stops the run if it starts more than 2 hours after that time. Later triggers therefore do nothing. You can switch it off in the portal once it has finished.
- **Editing the flows:** change the JSON in `src\Workflows\` and keep the `__TOKEN__` placeholders. The script replaces them:

  | Token | Replaced with |
  |---|---|
  | `__RECIPIENT__` | `-Recipient` |
  | `__MAX_MEMBERS__` | `-MaxMembers` |
  | `__DAYS__` | `-BackfillDays` |
  | `__TIMEZONE__` | `-TimeZone` |
  | `__BACKFILL_START__` / `__BACKFILL_GUARD__` | backfill trigger start time / cutoff for the run-once check |
  | `__BACKFILL_STATE__` / `__BACKFILL_STATUS__` | `1`/`2` (on) with `-Backfill`, otherwise `0`/`1` (off) |

  Because of these tokens, don't build `src\` directly with `pac solution pack`. Always use the script; `-PackOnly` is enough to check a change.
- **Editing in the portal** works, but the next run of the script overwrites those edits. Copy any portal changes back into `src\Workflows\` first. One way is to export the solution and run `pac solution unpack`.

## Creating the rule by hand

If you use the new Outlook, Outlook on the web, or `-SkipOutlookRule`, create the rule yourself:

1. Outlook → **Settings** → **Mail** → **Rules** → **+ Add new rule**.
2. Name it `Teams chats -> Teams folder`.
3. Condition: **Subject includes** `[Teams]`.
4. Action: **Move to** → `Teams` (create the folder first if needed).
5. Tick **Stop processing more rules** and save.

## Removing everything

```powershell
pac solution delete --solution-name TeamsChatForwarder    # removes both flows and the connection references
```

Then delete the rule (Outlook → **Rules** → `Teams chats -> Teams folder`) and, if you want, the `Teams` folder. The two connections stay in Power Automate → **Connections** until you delete them.

## Limitations and known behaviour

- **One email per message.** Busy small chats produce a lot of mail. Lower `-MaxMembers` to cut it down.
- **Your own messages** are forwarded too.
- **Edited or deleted messages** aren't updated in Outlook. The first version sent is what you keep.
- **Channel posts** (Teams → channels) aren't included, only chats. The trigger covers chats only.
- **The forwarder subject has the sender only, not the chat name,** because the trigger doesn't return the chat name. Backfilled mail includes the chat name.
- **If the member count can't be read**, the message is forwarded anyway, so nothing is quietly dropped.
- **Images and attachments** show up as links or placeholders from the Teams HTML. Files aren't copied.
- **Microsoft Teams trigger limit:** the "new chat message" trigger supports one user per flow. Each person deploys their own copy.

## Files

```
integrations/teams/
├── Deploy-TeamsChatForwarder.ps1   # everything: checks, render, pack, import, Outlook rule
├── README.md
├── src/
│   ├── Other/
│   │   ├── Solution.xml            # solution manifest: publisher "DirkP", prefix "dp", both flows as root components
│   │   ├── Customizations.xml      # the two connection references
│   │   └── Relationships.xml
│   └── Workflows/
│       ├── TeamsChatForwarder-FE0138DE-….json(.data.xml)   # live forwarder (template)
│       └── TeamsChatBackfill-3B7C9E52-….json(.data.xml)    # run-once backfill (template)
└── out/                            # build output and settings.json with your connection IDs (git-ignored)
```
