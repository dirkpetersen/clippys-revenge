# Calendar and meetings

Three tools work with your calendar: [`list_events`](tools.md#list_events),
[`find_free_times`](tools.md#find_free_times) and
[`create_meeting_draft`](tools.md#create_meeting_draft). They read Outlook live, so
Outlook must be running. Clippy never sends anything: a meeting is saved unsent and you
send it from Outlook.

## Listing events

`list_events` returns events in a window, with recurring events expanded, at most
500, sorted by start. Without arguments it covers 7 days from today 00:00 (`days`
can be 1 to 366, or Claude passes `start` and `end`). Each event has its id, subject, start, end, all-day flag, location, organizer, whether it recurs and
its busy status. Pass `mailbox` to read a [shared mailbox's](indexing.md#shared-mailboxes)
calendar. It only reads; nothing is changed.

## Finding a free time

`find_free_times` reads Outlook free/busy for you and the attendees, combines it
with your working hours, and suggests the first free blocks that are long enough.
Nothing is booked.

A typical flow:

1. You paste a list of attendees, as copied from an Outlook address line.
2. Claude calls `find_free_times` and shows suggestions such as
   `1. Tue 10/15 1-3 PT`.
3. You say "book number 2". Claude passes that suggestion's `start` and `end` to
   `create_meeting_draft`.

Things to know:

- People whose free/busy can't be read, such as people outside your Exchange
  organization, are listed as unknown and ignored. Check with them yourself.
- Working hours, business-days-only, the time-zone label and whether tentative
  counts as busy come from [Settings, Scheduling](settings.md#scheduling). Claude can
  override the hours and business days per call.
- Suggestions are whole free blocks, in local time. They are ranked: times right
  before or after your own meetings, or at the start or end of your working day,
  come first (within 15 minutes of a meeting, on the same day), then times next to
  tentative meetings, then the rest, each group in date order. Free/busy can't tell a
  meeting from other busy time, so "next to a meeting" means "next to busy time". Each
  suggestion's `adjacent` says `busy`, `day_edge`, `tentative` or `none`. If your own
  calendar isn't checked (`include_me` off, or your free/busy can't be read), no time
  is ranked above another.
- At most 50 attendees, and at most 60 days ahead.
- The tool offers free time from now on, with no extra lead time. AI drafts add a
  lead time of their own; see [AI drafts](ai-drafts.md#meeting-times).
- Besides the blocks, the result has **offers** of exactly the meeting length and an
  `offer_text` with one option per line, ready to paste into an email. For people
  outside your organization, each line also shows the time in their time zones; see
  [Time zones of people outside your organization](#time-zones-of-people-outside-your-organization).
  See [`find_free_times`](tools.md#find_free_times).
- Clippy's [AI drafts](ai-drafts.md#meeting-times) use the same offers when an email
  asks for a meeting.

## Time zones of people outside your organization

When a recipient is outside your organization, Clippy looks up their time zone itself
and shows each option in it, next to your own time. People inside your organization
get no extra zone. An address counts as inside when it is your own address, the
shared mailbox's address, or when it has the same domain as yours (or a subdomain of
it), unless your own address is at a mail provider such as `gmail.com`: then everyone
but you counts as outside.

```
1. Tue 12/2  10:00–11:00 PT  (13:00–14:00 ET, 19:00–20:00 CET)
2. Tue 12/2  17:00–18:00 PT  (Wed 10:00–11:00 JST)
```

- **Up to 3 extra zones per line**, in order from west to east. A zone with the same
  UTC offset as yours, or as a zone already shown, is left out. Zones you ask for
  with `time_zones` or `offer_cet` come first, then the zone shared by most
  recipients.
- **Labels.** Zones with a well-known short name show it: `PT`, `MT`, `CT`, `ET`,
  `AT`, `NT`, `AKT`, `HT`, `UK`, `WET`, `CET`, `EET`, `MSK`, `TRT`, `GST`, `IST`, `PKT`,
  `SGT`, `HKT`, `JST`, `KST`, `AET`, `AWST`, `NZT`, `BRT`, `ART`, `SAST`, `WAT` and `EAT`.
  The label doesn't change with the season, so Central European time stays `CET` in
  summer. Other zones show their offset, such as `UTC+8` (China) or `UTC+5:30`.
  When the time falls on a different day in that zone, the line shows the day name,
  as in `Wed 10:00–11:00 JST`.
- **Office hours of everyone.** An option is in office hours when, in every shown
  zone, it starts at 08:00 or later and ends by 18:00 on the same day. Those options
  come first. If there aren't enough, the others follow in a second list, numbered
  on from the first. Its heading is `Outside European office hours:` when every
  shown zone is in Europe, and `Outside office hours in some time zones:`
  otherwise. This comes before everything else: a recipient is never offered a time
  outside their office hours just to reach a second day.
- **Spread over days.** When any recipient is outside your organization, the options
  are spread over at least two days when your calendar allows, with at most half of
  them (rounded up) on any one day: 3 of 5, 2 of 3 or 4. If only one day has free
  time, the rest come from that day. Meetings with people inside your organization
  are not spread.
- **Next to your meetings first.** Within those rules, times right before or after
  your meetings, or at the start or end of your working day, come before the others.
  The start and end are your working hours for the search.

### Where the zones come from

Clippy never asks an online service where a domain is, because that would send the
domains of your contacts out. A zone comes from the first of these that knows:

1. **You.** A zone you set with
   [`set_domain_time_zone`](tools.md#set_domain_time_zone).
2. **Mail you received.** The time zone offset at the end of the `Date` header of mail
   from that domain that is already in your index, for example `-0800`. Clippy
   reads it from the mail when you ask for times (never while it syncs): at most 6
   emails per domain and 12 per request, spread over different months so that both
   summer and winter time are seen. It needs at least 3 usable offsets, and a zone
   that fits at least 80 % of them: `-0800` in January and `-0700` in July give
   `America/Los_Angeles`. Mail from a mail provider such as `gmail.com` teaches
   nothing, because those addresses are used all over the world. Once a domain has
   8 usable offsets, or 24 emails have been looked at, Clippy stops reading more.
3. **The country in the address.** A built-in table for domains such as `.de`,
   `.jp`, `.co.uk` or `.in`. Only countries where nearly everyone lives in one time
   zone are in it. Domains such as `.com`, `.us`, `.ca`, `.au`, `.ru` and `.io` give no zone.
4. **None.** The line then has no extra zone for that person.

What is stored: for each email, the domain, the offset in minutes and the date, in your
own index only (shared mailboxes' indexes never get any). Never the header text, an
address or a subject. The tools can't read these tables, and they go away with the
email when it ages out or the index is rebuilt. A zone you set yourself stays until
you clear it or **Rebuild index…** deletes your own index, so after a rebuild you
set it again.

Known limits:

- Offset `+0000` is ignored, because mail servers (Microsoft 365 often) stamp UTC
  whatever the sender's zone. UK, Irish, Portuguese and Icelandic domains get their
  zone from the country table instead.
- Mail from inside your own Exchange organization has no such header and teaches
  nothing.
- A sender's mail program can write any offset.
- A company with offices in several zones gets the zone most of its mail shows, or
  none.
- If all the mail seen is from summer, `America/Los_Angeles` can't be told from
  `America/Phoenix`; Clippy picks Los Angeles.
- A domain you have no mail from gets only the country table.

### Choosing the zone yourself

- For one request, ask Claude to pass `time_zones`, for example "ET", "Asia/Tokyo" or
  "UTC+5:30" (up to 3, separated by `,` or `;`).
- To fix a wrong zone for good, tell Claude, for example "Clippy has the wrong time
  zone for example.org, it's Tokyo". Claude calls
  [`set_domain_time_zone`](tools.md#set_domain_time_zone). Give an empty zone to
  forget it again.
- For someone in Europe whose zone Clippy doesn't know, Claude sets `offer_cet`.
- `recipient_zones` in the result says what Clippy found for each outside recipient
  and where it came from: `user`, `headers`, `tld` or `none`.

## Meeting drafts

`create_meeting_draft` saves a meeting in your calendar **without sending it**.
Clippy never sends anything, neither mail nor meetings. Outlook's object model can't
add a Teams or Zoom link, so you add the link yourself and send the invite from
Outlook.

The workflow:

1. You ask Claude Code to book a time, for example "make the invite for option 2".
   Claude calls `create_meeting_draft` with the attendees, subject, start and end.
2. The meeting is saved **unsent** in your calendar with the orange category
   **Clippy draft invite**.
3. If the invite answers an email, Claude passes `reply_to_id` and Clippy also saves
   a [note in Drafts](#the-note-in-drafts).
4. The tray icon shows a [yellow badge](tray.md#attention-badge) with the number of
   draft invites, and the tray menu has **Draft invites (n)**.
5. You open the meeting from that list, or from your calendar. Add the Zoom or Teams
   link and click **Send** in Outlook.
6. Within a few minutes Clippy sees that the invite has gone out and removes its
   category. Any other category you set stays, and the badge count goes down.

Before anything is created, every recipient must resolve in Outlook, and a
`reply_to_id` must name an email Clippy can find. If either check fails, nothing is
created and Claude is told which recipients or which id to fix.

### Invite mode

Set it in [Settings, Scheduling](settings.md#scheduling), **Meeting invites**:

| Mode | What happens |
|---|---|
| **Draft only** (default) | `create_meeting_draft` saves the meeting unsent |
| **Disabled** | The tool refuses. Claude is told to ask you to enable it |

Older versions had a **Send** mode with a confirmation dialog. It is gone. A saved
**Send** now loads as **Draft only**, and the confirmation timeout is ignored.

### The category

Every meeting draft gets the category **Clippy draft invite**. If your category list
doesn't have it yet, Clippy adds it once, in orange. It never changes a category of
that name that you already have, and never removes it from your list.

When you have sent the meeting, Clippy removes only this category and saves the
meeting. Saving a category change doesn't send anything. If you removed the category
yourself, Clippy changes nothing. It skips a meeting while you have it open in
Outlook and tries again later.

**To dismiss a meeting draft you don't want to send,** remove the **Clippy draft
invite** category from it. At its next check Clippy stops tracking it, and it leaves
**Draft invites** and the tray badge. The meeting itself stays in your calendar
unchanged. The check runs when you open the tray menu, and at most every 5 minutes
after a sync.

### Draft invites in the tray

**Draft invites (n)** is in the [tray menu](tray.md#tray-menu) while at least one
meeting draft is waiting, and hidden when there is none. Each line shows the day,
time and subject, for example `Tue 11/18 10:00–11:00  Project kickoff`. Meetings in a
shared mailbox's calendar add the mailbox name. The list is sorted by start and shows
at most 15 lines, then a greyed `and <n> more`. Click a line to open the meeting in
Outlook. Clicking only opens it; it writes nothing. After you restart Clippy, lines
may read `Draft invite saved <day and time>` until the first check.

Clippy checks the list when you open the menu and after sync cycles, at most every
five minutes. A meeting you deleted is dropped from the list. A meeting that ended
more than 30 days ago and was never sent is dropped too, but it keeps its category.
If a meeting has gone from your calendar when you click it, a balloon says `That
draft invite is no longer in your calendar.` and the line is removed.

While Outlook isn't running, the lines are greyed out and the last line says
**Start Outlook to open them**. While Outlook is not responding they are greyed out
without that line.

### The badge on the tray icon

While draft invites are waiting, a small yellow badge with their number sits in the
top-right corner of the tray icon: `1` to `9`, then `9+`. The tooltip adds `· 2 draft
invites need your attention`. The badge keeps its last count while Outlook is closed,
because the meetings still need you, and disappears when the count reaches zero.
See [the badge on the tray page](tray.md#attention-badge).

### The note in Drafts

When Claude passes `reply_to_id` (the `id` of the email that asked for the meeting),
Clippy saves a reply draft to that email. The reply starts with a highlighted note:

> [[Draft invite saved in your calendar: Tue 10/15 10:00–11:00 PT "Project sync".
> Open it from the Clippy tray (Draft invites) or your calendar, add the Teams or
> Zoom link and send it. Delete this note before you send this reply.]]

Below the note is an empty paragraph for your own text. Delete the note before you
send the reply. If an [AI draft](ai-drafts.md) already answers the email, it is left
alone, and the note is a second reply draft.

For a meeting in a shared mailbox's calendar the note says `in the calendar of
<address>` and `or that calendar` instead.

If the note can't be saved, the meeting is still saved and the result has a
`note_error` that says why, for example `The meeting was saved, but the note in
Drafts couldn't be created: <reason>.`

### Shared mailboxes

With `mailbox`, the meeting is saved in that shared mailbox's calendar, and free/busy
checks include that mailbox instead of yours. You need delegate or editor rights on
that calendar; without them nothing is created and Claude is told to ask you to get
access or to leave `mailbox` empty. The category is set on the meeting, but
Outlook shows it without the orange color unless that mailbox's category list has it.