# BragaDesk — CLAUDE.md

> This file is the project's source of truth. AI tools read it in full before writing code.
> Section 1 is what the app does and what was decided while building it. Sections 2–15 are the rules for the code.

---

## 1. This app

### 1.1 Identity
- **Name:** BragaDesk. Created by Luis Bragagnolo. The name is kept in one place where practical (`app-info.ts`, §1.17), so a rename is cheap.
- **What it does:** A simple customer manager (CRM) for a small business whose home screen is **Today — "what needs you today."** The owner types what happened in plain words ("Talked to Mike, wants a quote by Friday"); the AI proposes the records (call logged, task, due date); the owner confirms. Records update as a side effect of acting — the user lives in Today, not in lists.
- **Who it's for:** the owner of a small business and a few people working there, on their own computer. **People who have never used a CRM.**
- **Runs on:** local machine only (API + PWA on localhost, **PostgreSQL 18 installed locally**). The app creates and updates its database when it starts (§1.31). Ready for a server since batch 10C (`docs/DEPLOY.md`); nothing in the repository deploys it. The same app can run as a public demo, on a server and a database of its own (§1.30).

### 1.2 Tenancy & modules
- **Tenant = Account** (`AccountId`), exactly as §8. Every table has it from the start: adding it later would touch all of them.
- The Account has a **`Modules`** setting (flags): `CustomerManagement` (on), `SupplierManagement` (off, future). Endpoints of a module the Account lacks return 404 (guard via a MediatR behavior or attribute).

### 1.3 Optional modules used now
☑ AI ☑ Teams ☐ PDF ☐ Files ☐ Charts ☑ Help center ☐ i18n
Email: **one-to-one, from the user's own mailbox, only when they press Send** (see 1.7).

### 1.4 Product rules (apply to every feature)
1. **Every screen answers "What should I do next?"**, not "What data do you want to view?"
2. **The user lives in Today.** People, Companies, Deals and Activity screens exist for looking things up; daily work happens from Today and quick capture.
3. **Never make the user maintain data just so the AI looks smart.** No feature may depend on data the user won't reliably keep up.
4. **AI is assistive, never autonomous.** It proposes; the user confirms ("I'll create this — OK?"). Nothing is saved from AI output without confirmation. No autonomous outreach.
5. **The AI never invents numbers.** A deal value, date or amount is stored only if the user stated it. Enforced in code (§9 AI).
6. **Today is built by plain, testable rules — not by AI.** AI is used for capture (text → proposed records) and drafting (follow-up messages). Ranking stays deterministic.
7. **Sort, don't label.** No High/Medium/Low priorities; the list order is the priority. One item may be promoted to "Do this first."
8. Keep the data model **boring and standard**; innovate on the interaction on top of it.
9. **Never describe a contact by size, area or where their record came from** in a template, a draft or any text they may read: those are internal notes, and partly guesses.

### 1.5 Domain model (v1)
Entities live in `Domain/Entities`; enums in `Domain/Enums`. All owned entities implement `IAccountOwned`; user content derives from `SoftDeletableEntity` (`ISoftDeletable` + `MarkDeleted`). Relationships are **FK-only** (no navigation properties), all `DeleteBehavior.Restrict`.
- **Account** — name, `Modules`, `TimeZoneId` (IANA, default `America/New_York`; "today" and due dates resolve against it), `FollowUpCadenceDays` (7, range 1–90), `FollowUpMaxAttempts` (3, range 1–10), `StaleDealDays` (14, range 1–180), `DailyNewContacts` (5, range 0–25), `FocusTags` (jsonb, like tags), `PostalAddress` (optional, ≤ 300, several lines), `AiEnabled` (false), `AiDailyCapUsd` (1, range 0–50), `AiMonthlyCapUsd` (10, range 0–500), `AboutMyWork` (optional, ≤ 2000), `NeverUseWords` (jsonb, ≤ 50 of ≤ 50 characters), `StartingPlace` (optional, ≤ 200) and `NewContactsNearestFirst` (false; both §1.33), `WhatWeDo` (optional, one paragraph, ≤ 1000), `Website` (optional), `OptOutSentence` (≤ 300; emptied = the standard one). The name is also the business name in messages. `EndsUtc` and `HasSampleData` are only for the public demo (§1.30); a normal account never ends. Defaults and ranges live only in `Domain/Common/AccountDefaults`; changed through `UpdateSettings(...)`, `UpdateNewContacts(...)`, `SetPostalAddress(...)`, `SetWhatWeDo(...)`, `SetWebsite(...)` and `SetOptOutSentence(...)`.
- **User** — `AppUser` (Infrastructure/Identity, derives from Identity's user, Guid key): email (= UserName), display `Name`, `AccountId`, `CreatedUtc`; role `Owner` or `Member` (`Domain/Common/UserRoles`; **on screen `Owner` is always "Manager"**, and an account can have several), `DeactivatedUtc` (removed from the team; empty = active), `IntroductionSeenUtc`, `GettingStartedHiddenUtc`. Not `IAccountOwned` — see §1.13. `TodayShowsEverybody` = what Today opens on for them (§1.6).
- **TeamLink** — an invite or a link for a new password (`Kind`): only the SHA-256 of its random token, email, role, who made it, when it expires, when it was used or cancelled. Not user content, so no soft delete. Limits in `Domain/Common/TeamLimits`: 7 days, 24 hours, 25 people.
- **Who did it** — the user's id on the row, taken from the sign-in and never from the request: `Activity.ByUserId`, `TaskItem.CreatedByUserId` and `CompletedByUserId`. Empty = not known, and then nobody is named. An import note has nobody ("Import"). Foreign keys to the users are `Restrict`: a user with history can never be deleted, only deactivated.
- **In charge** (`ObservedEntity.InChargeUserId`, on Company and on a Person without one) — one user of the same account, or nobody. A deal and a person at a company follow the company. **Never call this "owner"**, on screen or in code: `Owner` is a role.
- **Company** — name, website, phone, email, industry (a field, never a tag), city, state, `ZipCode` (optional, ≤ 20), `Source`, `Status`, `DoNotContact`, tags. Methods: `Rename`, `UpdateDetails`, `ChangeStatus`, `SetDoNotContact`, `SetTags`.
- **Person** — name (one field: imports look like "Rod (Rodrick) Pennywhistle"), title, email, phone, LinkedIn URL, optional `CompanyId`, own `Status` (used only when there is no company), `Source`, `DoNotContact`, `IsPrimaryContact`, tags. A person may exist without a company. **Primary contact:** at most one non-deleted per company (`MakePrimaryContact` / `ClearPrimaryContact`, partial unique index); cleared when the person leaves, moves to another company or is deleted. `EffectiveStatus(company)` returns the company's status when linked, else the person's; `IsEffectivelyDoNotContact(company)` is true if the person **or** their company is DoNotContact. Both require the person's own company (or null when none).
- **Observation** (`ObservedEntity`, the base of Company and Person) — what the user noticed about them: one line, ≤ 500, with `ObservationWrittenUtc`, `ObservationUsedUtc` and `ObservationUsedWith`. It lives on the company, or on a person without one. Another text is new and unused; "Still true" renews the date only.
- **Status** (`RelationshipStatus`): `Lead`, `Customer`, `PastCustomer`, `NotInterested`. (One list, a status — no Salesforce-style "lead conversion".)
- **Source**: `Website`, `Referral`, `LinkedIn`, `Ad`, `WalkIn`, `Import`, `Other`.
- **Deal** — title, optional `CompanyId`/`PersonId` (**at least one**), `Stage` (one default pipeline: `New → Contacted → Meeting → ProposalSent → Won | Lost`), optional `Value` (user-stated only, USD, ≥ 0, ≤ 2 decimals, `numeric(18,2)`), optional `ExpiresOn` (`DateOnly`, quote/proposal expiry), optional `ExpectedCloseOn` (`DateOnly`), optional `ProposalUrl` (absolute http/https only, ≤ 1000), `WonUtc`, `LostUtc`, optional `LostReason`. `MoveToStage` moves between open stages only; `MarkWon`/`MarkLost(reason)` close; a Won/Lost deal changes stage only after `Reopen(openStage)`, which clears the close details.
- **Activity** — `Type` (`Call`, `Email`, `Meeting`, `Note`, `LinkedInMessage`), `Direction` (`Outbound` = we contacted them, `Inbound` = they contacted/replied, `Internal` = notes), `OccurredUtc`, summary (≤ 4000), links to company/person/deal (**at least one**). Notes are always Internal; other types are Inbound or Outbound (the follow-up rules count Outbound attempts since the last Inbound). `IsNoContact` = shown, but not contact (automatic reply, email that came back). **Append-only:** no edit methods, only soft delete; reading the mailbox may mark it as no contact, or attach the person once known. `NoReplyNeededUtc` and `NoReplyNeededByUserId`: a message of theirs that needs no answer (§1.34); it changes nothing of what happened.
- **TaskItem** (not `Task`, to avoid `System.Threading.Tasks.Task`; table `Tasks`) — title, optional `DueOn` (`DateOnly`, the account's local calendar), `CompletedUtc`, optional links to company/person/deal (**none required**: a personal task like "renew business license" has no link), `IsFollowUp` (a reminder made by "Remind me to follow up", not written by the user). Methods: `Complete`, `Reopen`, `Reschedule` (also snooze; a done task must be reopened first), `Rename`. `AssignedToUserId` = whose task it is: whoever creates it, unless given to a teammate (`AssignTo`).
- **Snooze** — a company or a person off Today until `UntilOn`, with the reason seen and the reply seen; one per company or person and user. Not user content, so no soft delete.
- **MessageTemplate** — name, channel (`Email`, `LinkedIn`), subject (Email only), body, `UseAsWritten` (false: true = no AI draft for it), `CheckedUtc` (when a person last saved it; empty for a starter nobody opened). Placeholders `{FirstName}`, `{Company}`, `{MyName}`, `{MyBusiness}`, `{WhatWeDo}`, `{Website}`, `{Observation}`; any other brace is refused on save (`Domain/Messages/MessageText`), `{PostalAddress}` with its own message. Templates never contain the address or the opt-out sentence: the app adds them.
- **Mailbox** — one per user: name as people see it, address, username, encrypted password, outgoing (SMTP) and optional incoming (IMAP) server and port, `SaveCopy` (true), `DailyLimit` (20, range 1–50). Belongs to the user, not to the whole account. Disconnecting deletes the password and keeps the rest. It also remembers when it was last checked for replies and what went wrong.
- **MailPosition** — one per folder of a mailbox: UIDVALIDITY, the last UID looked at, and when. Not user content.
- **ReceivedEmail** — one message of a contact found in the user's own mailbox: `MessageKey` (its Message-ID; unique per user), `Kind` (`Reply`, `Automatic`, `Undelivered`, `SentElsewhere`), name, address, subject, conversation ids, new text, quoted text, file names, whose it is, our email it answers, `Question` (`WhoIsIt`, `AddPerson`, `StopWriting`), what an opt-out changed (for Undo), seen, erased. **Only its own user may read it.** No soft delete; `Erase` empties it and keeps the row, so it is never read as new.
- **EmailFailedUtc** (Company, Person) — "This address doesn't work". Cleared when the address changes.
- **SentEmail** — one row per press on Send, saved before sending: the browser's `Key` (unique per user), `Kind` (`Message`, `Test`), `Status` (`Sending`, `Sent`, `Failed`, `Unknown`), from, to, subject, body, footer, our `MessageId`, links, `FollowUpOn`, the `ActivityId` it was logged as, and when it came back. Our record of what left, so no soft delete.
- **AiUsage** — one row per AI call: feature, model, outcome, tokens, cost, when. Never the text. Not user content, so no soft delete.
- **Next step** (computed, not stored) — the earliest open task, undated last. A company's covers tasks linked to it, its people and its deals; a person's or a deal's only their own.
- **Tags** (Company, Person) — normalized by `TagRules`: trimmed, lower-case, distinct, blanks dropped, ≤ 50 chars each, ≤ 20 per entity. Stored as one `jsonb` JSON-array column via a value converter + value comparer.
- **DoNotContact** — when set on a person or company, Today never suggests contacting them and follow-up cadences stop. One opt-out list for every future module.
- **Enums** are stored and sent (JSON) as **integers**, numbered from 1 so 0 means "missing".

### 1.6 Today (the home screen)
Built by a pure, unit-tested **Today engine** (`Domain/Today/TodayEngine`: no EF, no clock; "today", the settings and the facts are passed in). The same data always gives the same order.
- **Reasons, in order of importance** (`TodayReason.Rank()`; numbered in this order, except that `AddressFails` came later):
  1. **They replied:** (with the beginning of the message and "Reply", for the mailbox's own user) the latest contact is Inbound, nothing Outbound followed it, no task that is still open was created since it was recorded, and nobody said "No reply needed" (§1.34).
  2. **Quote expired or expires today:** open deal, `ExpiresOn` <= today.
  3. **Overdue task.**
  4. **Task due today.**
  5. **This address doesn't work:** an email came back for good. Until the address changes, they are reached another way, or the user plans a task.
  6. **Won deal with no open task:** "Schedule the first step", for 30 days after winning.
  7. **Follow-up due:** the latest contact is Outbound, `FollowUpCadenceDays` have passed, tries since their last reply are below `FollowUpMaxAttempts`, and no open task covers it.
  8. **Open deal with no next step** (no open task linked to it), **or with no activity for `StaleDealDays`.**
  9. **Maximum attempts reached with no reply:** "Try later or let it go?", also only after `FollowUpCadenceDays`.
- **One item per company** (or per person without one): the most important reason, the others listed under it. A task linked to nothing stands alone.
- **Ties:** higher deal value (the company's open deals plus a won deal still asking for its first step), then the oldest date, then name, then id.
- **Left out:** anything effectively Do Not Contact, and Not interested, except tasks the user wrote. Follow-up reminders made by the app (`TaskItem.IsFollowUp`) are left out too.
- **Import notes never count as contact** (`Domain/Common/ContactRules`). Our own notes don't either, nor automatic replies and emails that came back (`Activity.IsNoContact`).
- Every reason is a plain sentence. Never a priority label, a score or a probability.
- **Snooze** (tomorrow, 3 days, next week), one per company or person. The item returns on its day, or earlier when a more important reason or a newer reply appears. Its due tasks move to that day too. Snoozing a task on its own just reschedules it.
- **New people to contact:** a separate section, never mixed into the list. `DailyNewContacts` (0 = off) leads never contacted, in "best to contact first" order (or nearest first, when Settings says so: §1.33), with at least one of the `FocusTags` when there are any. First contacts made today count toward the number; then "Done for today" and "Show 5 more". "Not a fit" sets Not interested; "Skip for now" is 30 days.
- **Screen:** greeting and one line (number of items, money, what to start with); "Do this first" with one main action that fits the reason (`pages/today-actions.ts`); "Then", 10 at a time; the new people; the weekly line. The money is the open deals of the listed items, each once, and is left out when nobody entered a value. Weeks start on Monday in the account's time zone.
- **There are no meetings with a time**, because tasks have dates only. "Today's meetings" needs a time on tasks first; not built.
- **A team** (two or more users): Today opens on **Mine** = what I'm in charge of, my tasks, and what has nobody in charge. **Everybody** = the whole account, with names. The choice is remembered per user, and the number in the menu follows it. A reply is in "Mine" of the mailbox's user, and of the user in charge without its text. New people to contact come only from companies with nobody in charge. The users are facts passed to the engine; with one user it gets none and nothing changes.

### 1.7 Email & outreach
- **BragaDesk sends an email only when a person presses Send on that one message. It never sends by itself, never on a schedule, and never in bulk.** It never tries again by itself either.
- It goes out through the user's **own mailbox** (Settings → Email). There is no mail server of the app's own, and no campaigns: those belong in an outside tool.
- One recipient per message. No CC, BCC or attachments. Plain text only, and no tracking of any kind.
- Before sending, the user sees From, To, subject and the complete text.
- **One footer, made only by the server** (`Domain/Messages/EmailFooter`): the postal address, a blank line, the opt-out sentence. It goes under every email, for Send, copy and the user's own mail app, never on LinkedIn. **Nothing looks inside the message to decide whether to add it.** It can't be removed until that person has replied; after that it is a choice, off to begin with. The screen shows it read-only, exactly as it will be sent.
- **What the message needs must be there** before it leaves in any way: `{Observation}`, `{WhatWeDo}`, `{MyName}`, `{MyBusiness}`, `{Company}`, `{FirstName}` outside a greeting, and for email the postal address. One message names all that is missing, each with a link. An empty `{Website}` is not missing: it goes, with the " · " before it.
- **No first name:** a greeting ("Hi {FirstName},", "Dear {FirstName},") becomes "Hello,". Never "Hi there,".
- **Observation:** asked for only when the message uses it. Used before → asks first. More than 60 days old (the account's calendar) → "Still true" has to be ticked.
- **Words to never use** are looked for in every message (whole words, any case; not in the company's name, the observation or the footer) and only ask: "Send anyway?" AI drafts keep the strict check.
- **Do not contact on a company covers everyone there,** also people added later. It is read again at the moment of sending, for Send, copy, own mail app and AI drafts.
- Emailed in the last 3 days: it asks first ("You emailed Odette yesterday. Send anyway?"). At most `DailyLimit` emails a day, test emails included.
- **Don't contact twice (a team):** when a teammate is in charge, or reached that company or anyone there in the last 14 days (`ContactQuestion.TeamDays`), the app asks before contacting: "Ana called Odette yesterday. Contact them anyway?" On Write message, Send, copy, own mail app, Call and LinkedIn. **One question** for this and the 3 days above, never two. The server decides, again at the moment of sending. Do not contact is stronger and comes first.
- **Without a mailbox** the message opens in the user's own mail app (`mailto:`), and "What happened?" logs it. With one, that is the second choice. LinkedIn messages are always copied. The server checks these too, and gives the exact text.
- "Draft with AI" rewrites the chosen template, always editable, unless the template is "Use exactly as written"; if the draft fails our checks twice, the plain template is shown.
- **Replies are read from the user's own mailbox, and it is never written to by reading:** folders are opened read-only, nothing is marked as read, moved or deleted. (The one thing BragaDesk ever adds is the copy of a sent email, `SaveCopy`.) When the app starts, every 5 minutes, and with "Check mail" (menu) or "Check now" (Settings).
- **Only two kinds of message are kept:** an answer to a message of ours, and one from the exact address of a contact. From Spam, only answers. About everything else nothing is stored or logged.
- **A clear no is obeyed at once** ("no thanks", "stop", "unsubscribe", "remove me", "no gracias" and nothing else in the answer): Do not contact, a notice, and Undo. We promise it in every email. A less clear one changes nothing and asks. **Only the new text is judged,** never the quoted part: our own footer says "no thanks".
- **An automatic reply is not a reply:** the follow-up stays. An email that came back is not contact.
- **An answer** keeps the conversation ("Re:", In-Reply-To, References), without the footer unless ticked.
- **Nothing from a reply goes to the AI.** What they wrote is always shown as plain text; links in it are never links, images are never loaded, files never downloaded.
- Disconnecting stops the reading and asks whether to delete the saved messages.

### 1.8 Import
- Import companies and people from **.xlsx / .csv**, on the screen (Companies → Import, §1.25): `POST /api/v1/import/companies/preview` (saves nothing), then `/confirm` with the same file and the preview's SHA-256. The same from a script: `tools/import.ps1`.
- **Sheet:** the one that was chosen. Without a choice, .xlsx reads ONLY the sheet named "All" when there is one (the other sheets repeat its rows), else the first sheet. .csv is UTF-8, comma-separated. Limits (5 MB, 2,000 rows) live in `ImportLimits`.
- **Columns** can have any name: the person says what each becomes (`mapping`, §1.25). Without a mapping they are matched by header name (any case, any order), as follows; unknown ones are ignored and listed in `ignoredColumns`. Only `Company` is required.
  - Company, Website, City, State, ZIP code (or ZIP), Industry, Email, Phone → the same Company fields. **Industry is a field, not a tag.**
  - Segment → one tag without its leading number ("2-East" → "east"). `extraTag` → a tag on every company of the file.
  - Person 1–3 Name / Title / LinkedIn URL → linked People; the first one present is the primary contact. Contact name / Contact role → an extra person only when not already one of them (compared without case or punctuation).
  - People confidence → `confidence-high|medium|low` tag on that row's people.
  - Why contact, Approx size, Contact page URL, Source URL, People source URLs, Date added → one Internal Note with labelled lines. Too long → People source URLs is shortened first; a note never fails a row.
  - Source = `Import`, Status = `Lead`.
- **Cleaning:** US phones → `704-555-0111`, anything else as it came; Website loses its query string and fragment.
- **Duplicates** (within the file and against the account): normalized website, then name. Skipped whole; existing data is never overwritten. A match that was soft-deleted is skipped as `previously_deleted`: an import never brings back a deleted or do-not-contact company.
- **Real data is never committed to git.** Seed and tests use synthetic sample files under `seed/`; the example file of the screen is `public/help/import-example.xlsx`.

### 1.9 Deferred (do NOT build until told)
More roles than the two, the app sending invites or password links itself, one user in several accounts, 2FA, email confirmation & password-reset emails, i18n, export and close-account, Supplier Management, voice input, reports/forecasting/workflow builders/custom fields, the tenant-isolation suite (the project and its runs against a shared database), sending or reading email while the server sleeps, deploying by script, road distances and driving time, a map, an online service for places, countries other than the United States.

### 1.10 Build plan (one batch per Claude Code session; each tested before the next)
1. Scaffold + architecture tests + reference slice (`GetCompanies`) + `Result<T>`, paging, validation and read-only behaviors.
2. Domain model (§1.5) with factories/guards + configurations + initial migrations + unit tests.
3. Auth: Identity + JWT + refresh cookie; registering the first user creates its Account.
4. Core API: Companies, People, Deals, Activities, Tasks, Account settings (CQRS, account-scoped).
5. Spreadsheet import (API with preview + confirm, `tools/import.ps1`); primary contact, proposal link, next step, preset views.
6. PWA, in two parts:
   - **6A (built):** PWA shell, sign-in, Companies and People (with the next step on every row, preset views with counts, tag and reachable filters), activity logging with a follow-up task, tasks, a temporary Today, `tools/dev.ps1` / `e2e.ps1` / `backup.ps1`, **Playwright end-to-end tests** (headless, one command).
   - **6B (built):** Deals as a **pipeline board** (columns by stage with $ totals), with a warning on open deals that have no next step; the deal page; the Activity screen; Settings; several tags at once and "best to contact first"; theme picker and high contrast; end-to-end tests in `tests/e2e` with axe-core.
7. **(built)** Today engine and screen, snooze, new people to contact, **message templates**, the weekly line, "Asked not to be contacted".
8. **(built)** AI quick capture ("What happened?"), AI drafts, `{Observation}`, AI settings and caps, `tools/ai-check.ps1`.
9. In three parts:
   - **9A (built):** the user's own mailbox, sending one-to-one email from "Write message", "Show message" in the timeline.
   - **9A-2 (built):** one footer, the saved observation, missing pieces, words to never use, "Use exactly as written", new first email.
   - **9B (built):** windows that don't close by accident, five menu items, email button in lists, editing made visible; reading replies (IMAP), matched by our Message-ID.
   - **9C (built):** fixes from real use, the introduction and "Getting started", help everywhere, README.
   - **9D (built):** the import screen, the About page, license and notices, `tools/public-check.ps1`.
   - **9E (built):** pull requests closed for now, neutral sample data.
   - **Not built yet:** global search, more UI polish.
10. Teams and going public, in four parts:
   - **10A (built):** who did it, who is in charge, the question before contacting twice, Today for a team.
   - **10B (built):** the Team page, invites, two roles, removing and bringing back people, links for a new password (§1.28).
   - **10C (built):** ready for a server: one site for app and API, settings, Cloudflare, headers, the migration file, sleeping, `docs/DEPLOY.md`; Team in the main menu, with what the team is doing (§1.29). **Not built:** the tenant-isolation suite.
   - **10D (built):** the public demo with invented data (§1.30). Putting it online is done by hand.
   - **10E (built):** the app makes and updates its database, `dev.ps1` and `publish.ps1` ask for what they need (§1.31).
   - **10F (built):** small fixes before the launch; the demo is online (§1.32).
11. **(built)** Nearest companies first, and "Check mail" in the menu (§1.33).
12. **(built)** "No reply needed" on Today (§1.34).

### 1.11 Decisions made while building (batch 1)
- **Solution file is `BragaDesk.slnx`** (the .NET 10 SDK default). `global.json` pins SDK 10.0.405 (`rollForward: latestFeature`) because the machine also has SDK 11.
- **EF Core and Identity.EntityFrameworkCore packages share one patch version** (currently **10.0.16**, with Npgsql 10.0.4). It may be newer than the patch Npgsql was built on, as long as it is inside Npgsql's dependency range (10.0.4 accepts `[10.0.15, 11.0.0)`). *(The earlier rule, stay on Npgsql's exact patch because of an assembly conflict in the API, was dropped after batch 5: with all of them on 10.0.16 there is no conflict, because Identity.EntityFrameworkCore also brings `EFCore.Relational` 10.0.16 to the API.)* After a bump, check the build for MSB3277 and run all tests.
- **Result → HTTP:** NotFound 404, Validation 422, Conflict 409, Forbidden 403, LimitReached 409. ProblemDetails always carries `code` (and `errors` for validation); model-binding errors also return 422 `validation_failed`.
- **Pipeline order (MediatR):** ModuleGuard → ReadOnlyGuard → Validation → ManagerGuard (since batch 10B). Every MediatR request returns `Result` or `Result<T>`.
- **Module guard:** requests carry `[RequiresModule(...)]`. An account lacking the module (or not existing) gets 404. A token with no `accountId` passes the guard and gets zero rows from the tenant filter.
- **Query filters are named** (`QueryFilterNames.Tenant`, `QueryFilterNames.SoftDelete`, EF 10 named filters), so one can be lifted without the other.
- **Authorization fallback policy** requires an authenticated user everywhere; anonymous endpoints opt out with `[AllowAnonymous]` (only `/health` today).
- **Composition root** = `Program.cs` + `Middleware/ConfigurationMiddleware.cs`; the only API code allowed to reference Infrastructure/EF (architecture test).
- **`tools/ef.ps1`** runs `dotnet ef` with Infrastructure as both project and startup project (EF Design is private to Infrastructure). Since batch 10E only for making migrations; nobody needs it to run the app.

### 1.12 Decisions made while building (batch 2)
- **Enums as integers in JSON:** the `JsonStringEnumConverter` from batch 1 was removed. Enum values are explicit and start at 1; domain guards reject undefined values (including 0).
- **Tags storage:** one `jsonb` JSON-array column per entity (set by `TagsConversion`), with a value converter and a content-comparing value comparer. Chosen over a join table (tags are always read and written whole with their row, §6). Filtering by tag needs raw SQL (`Repositories/TagSql`, §1.14).
- ~~TaskItem needs at least one link~~ — relaxed in batch 3: TaskItem links are optional (guard and `CK_Tasks_HasLink` removed). Deal and Activity keep their at-least-one-link rules and constraints.
- **Activity direction rule:** Note ⇔ Internal; Call/Email/Meeting/LinkedInMessage must be Inbound or Outbound.
- **Deal value:** ≥ 0, at most 2 decimals (rejected, never rounded — no invented numbers), ≤ `Deal.MaxValue`. Deals can't be created already Won/Lost.
- **Check constraints** back the "at least one link" rules (Deal, Activity) and `Value >= 0` in the database.
- **Shared lengths** in `Domain/Common/FieldLengths`; configurations read the same constants.
- **Migration `AddCrmDomainModel`** backfills existing rows with literal defaults (Company Status=Lead, Source=Other, Tags=`[]`; Account settings = the defaults of that time). Literals, not constants, so the migration never changes when code does.
- **`MigrationTests.Model_has_no_changes_missing_from_the_migrations`** fails if the model changes without a migration (Npgsql model, no connection).
- **Query-filter coverage tests** discover every `IAccountOwned` / `ISoftDeletable` type by reflection; a new entity fails them until it is mapped and given a sample in `QueryFilterCoverageTests.Samples`.
- PostgreSQL `timestamptz` reads `DateTime` back as UTC. Writes are normalized to UTC (and, since batch 4b, to whole microseconds) by the interceptor.

### 1.13 Decisions made while building (batch 3 — auth)
- **Package:** `Microsoft.AspNetCore.Identity.EntityFrameworkCore` **10.0.16**, same patch as EF Core (§1.11). It was 10.0.15 until after batch 5; the bump cleared the moderate passkey advisory GHSA-47j5-f64q-w7xc (NU1902). In the API, `Microsoft.Extensions.Identity.Core/Stores` load from the shared ASP.NET Core runtime (10.0.16 on the dev machine), not the package, so keep the installed runtime patched too: a server needs the ASP.NET Core runtime **10.0.16 or later**. The app does not enforce this; on an older 10.0.x it starts normally and stays vulnerable. Passkeys are not used.
- **AppDbContext** derives from `IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>`; Identity tables keep their default names (`AspNetUsers`…). Roles `Owner`/`Member` are seeded with `HasData` (fixed ids and stamps).
- **AppUser is outside the tenant filter on purpose** (sign-in finds a user by email before any account is known). It is not `IAccountOwned`; users are only read through `UserManager` (`IdentityService`). `QueryFilterCoverageTests.NotTenantFiltered` lists this exclusion with its reason; any other mapped type with an `AccountId` and no tenant filter fails the tests.
- **Identity setup** (`Infrastructure/Identity/IdentitySetup`): `AddIdentityCore` (no cookie sign-in, no token providers, no SignInManager). Password ≥ 12 chars, upper + lower + digit + symbol, ≥ 5 distinct chars. Lockout after 5 failures for 15 minutes, on for new users. Unique email; UserName = Email (DB-level uniqueness via Identity's unique `UserNameIndex`); Identity's user-name character whitelist is off (email format is checked by the validators).
- **Login errors:** unknown email, wrong password and locked-out user all return the same 401 `auth.invalid_credentials` (same message). Unknown emails still run a password-hash verification so timing is similar. Register with a taken email returns 409 `auth.email_taken` — this does reveal that the email exists; accepted (rate-limited) until email confirmation exists.
- **New `ErrorType.Unauthorized` → 401** (bad credentials, invalid/expired/reused refresh token).
- **Registration:** `RegisterCommand` creates the Account (`Account.Create`, so defaults from `AccountDefaults`, Modules = CustomerManagement) and the Owner user in one DB transaction; a failure (e.g. weak password) leaves nothing behind. `Auth__AllowRegistration` defaults to **false** in code; `true` in launchSettings. Closed → 404.
- **Refresh tokens** (`RefreshTokens` table): 32 random bytes (base64url) returned only in the cookie; stored as hex SHA-256 (unique index); 14 days (`Auth__RefreshTokenDays`); created/revoked times and `ReplacedByTokenId` (self-FK). Rotated on every refresh. Presenting a **rotated** token again (it has a `ReplacedByTokenId`) revokes every active token of that user (all devices); one ended on purpose (sign-out, password change) is only refused (§1.18). `RevokedUtc` is a concurrency token, so two requests rotating the same token at once count as reuse. No cleanup job for old rows yet.
- **Refresh cookie:** `bd_refresh`, HttpOnly, Secure, SameSite=Strict, Path `/api/v1/auth`, expires with the token. Failed refresh and logout clear it.
- **CSRF:** refresh **and logout** require header `X-BD-CSRF: 1` and an `Origin` equal to `Client__Origin` (missing Origin is refused) → otherwise 403 `auth.csrf_failed`, checked before the handler runs.
- **JWT issuing lives in the API** (`Security/JwtAccessTokenIssuer`, next to the claim names and the validation setup), so `JwtOptions` moved from Infrastructure/Options to `API/Options` and Infrastructure needs no JWT package. Claims: `sub`, `email`, `accountId`, `role`, `jti`; 15 minutes.
- **Config:** `Client__Origin` replaces `Cors__AllowedOrigins__0` (CORS allows that one origin with credentials) and is a required setting outside Development (must be an absolute URL). `RateLimiting` section (defaults in `API/Options/RateLimitingOptions`): register+login 10 per minute per IP, refresh 30 per minute per IP; rejections are 429 ProblemDetails `rate_limited` with `Retry-After`. Client IP is the connection's remote address (no proxy handling — deferred with Cloudflare).
- **`/auth/me`** reads user and account from the database (not the token): user id, email, name, account id/name, role, modules (integer flags).
- **`tools/ef.ps1`** no longer aborts when `dotnet` writes warnings to stderr under Windows PowerShell 5.1.
- **Manual testing:** `src/BragaDesk.API/BragaDesk.API.http` (use the https profile; the cookie is Secure). Automated by `SmokeTests` since batch 4b.

### 1.14 Decisions made while building (batch 4 — core API)
- **Packages:** Infrastructure references `Microsoft.Extensions.Identity.Core` and `Microsoft.Extensions.Identity.Stores` **10.0.16** directly. They were added to clear HIGH GHSA-fq9x-gv3c-8fxr (NU1903) while Identity.EntityFrameworkCore was on 10.0.15. Since it moved to 10.0.16 (after batch 5) no known package advisories remain; keep the two on the same patch as Identity.EntityFrameworkCore, or drop them in the next upgrade pass if no longer needed.
- **Time:** handlers read the time only through `IClock` (Application; `SystemClock` over `TimeProvider` in Infrastructure; integration tests swap in `FakeClock`). "Today" is `clock.TodayIn(account.TimeZoneId)` → `Domain/Common/AccountCalendar.Today(utcNow, zone)` (pure, Domain, so the Today engine can use it). JWT issuing and the audit interceptor still use `TimeProvider` directly.
- **Instants from the client** (`occurredUtc`, activity `from`/`to`): "…Z" is UTC, an offset is converted to UTC, no offset is taken as UTC (`Common/Time/UtcInstant`).
- **Writes** go through feature repositories + `IUnitOfWork` (implemented by `AppDbContext`); one `SaveChanges` per command, after every id has been checked.
- **Ownership checks:** every id in a body or route is looked up through the tenant- and soft-delete-filtered sets; another account's id (or a deleted one) is 404 `not_found` with an entity-specific message (`CrmErrors`), before anything changes. A token without `accountId` gets 404 on writes. **List filter ids** (`?companyId=`) are not 404-checked: the tenant filter makes a foreign id match nothing.
- **Error codes (stable):** `has_dependents` (409; ProblemDetails carries `dependents: { people, openDeals }`), `do_not_contact` (409), `status_from_company` (422), `deal_closed` (409), `deal_not_closed` (409), `task_completed` (409), `owner_only` (403). `Error` gained `Details` (top-level ProblemDetails members) and `Error.Rule(code, message)` for a 422 with its own code.
- **Validation keys are camelCase** (`name`, `companyId`), matching the JSON/query names. Validators check trimmed lengths, tags as `TagRules` will store them (≤ 20 distinct after normalization, ≤ 50 chars), defined enums, open stages, deal value rules (never rounded). Validation runs before the Owner check, so invalid input to settings PUT is 422 even for a Member.
- **Creates return 201** with `Location`; edits return the updated DTO (200); deletes return 204. Request bodies with a route id are small records next to their controller; create commands bind straight from the body.
- **Routes:** sub-resources for single-purpose changes — `PUT …/status`, `…/do-not-contact`, `…/tags`; people `PUT|DELETE /people/{id}/company`; deals `PUT …/stage`, `POST …/won|lost|reopen`; tasks `PUT …/title`, `PUT …/due-on`, `POST …/complete|reopen`; `GET /companies/{id}/timeline`; `GET|PUT /account/settings`.
- **Company delete** is refused while it has non-deleted people or open deals. **Person delete** is refused while linked to open deals. Activities and tasks never block a delete and keep their links (history). Deal delete is never blocked.
- **Do Not Contact on activities:** an Outbound activity is refused if the linked company, the linked person (or the person's company), or the linked deal's company/person is Do Not Contact. Inbound and Internal are always allowed.
- **People:** get-by-id uses the domain helpers (`EffectiveStatus`, `IsEffectivelyDoNotContact`); the list computes the same rules in SQL (left join to the filtered company set) so filters and paging stay in the database. A test checks both agree for every row. Changing the status of a person with a company is 422 `status_from_company`.
- **Tag filter** (`?tag=`): the one raw-SQL spot (`Repositories/TagSql`): `"Tags" @> '["tag"]'::jsonb`; parameterized, composed with LINQ, query filters still applied. The tag is normalized like stored tags. Tested on PostgreSQL since batch 4b.
- **Sorting:** companies/people `name` (default) | `createdUtc` | `updatedUtc`; deals `updatedUtc` (default: newest first) | `expiresOn` | `value` — missing values last in both directions; value is ordered as `numeric` (exact; batch 4b removed the old `double` cast). Activities are always newest first. Tasks `dueOn` (default, undated last) | `createdUtc`. Id is always the final tie-breaker.
- **Timeline** = activities linked to the company, to its *current* non-deleted people, or to its non-deleted deals. A person who moves companies takes their activity history to the new company's timeline.
- **Tasks `overdue=true`:** open tasks with `DueOn` before the account's today (its time zone); due today is not overdue. `overdue=false` means "no filter".
- **Deal DTOs** include company and person names (sub-queries through the filtered sets).
- **Account settings:** GET (any user) returns values plus `limits` (defaults/min/max from `AccountDefaults`); PUT is for managers only (`[ManagerOnly]`, §1.28), role read from the database. `Account.IsKnownTimeZoneId` (IANA only) is shared by the validator and the domain guard.
- **Module guard coverage:** `ModuleGuardConventionTests` fails if any request in the Companies/People/Deals/Activities/Tasks/AccountSettings features lacks `[RequiresModule(CustomerManagement)]`.
- No schema change in this batch (no migration).

### 1.15 Decisions made while building (batch 4b — PostgreSQL tests)
- **SQLite is gone.** `Microsoft.EntityFrameworkCore.Sqlite` was removed from the integration tests; production code knows only PostgreSQL (no provider checks). Tags are `jsonb` straight from `TagsConversion` (the `BragaDesk:Tags` annotation stays only because the migration snapshots record it). The tag filter has only its jsonb branch. Unit tests stay database-free.
- **Test database per run** (`tests/BragaDesk.IntegrationTests/Postgres/TestDatabase`): server and credentials from `ConnectionStrings__DefaultConnection` (the old `ConnectionStrings__Default` when it is missing) in `src/BragaDesk.API/Properties/launchSettings.json` (first profile that has it, like `tools/ef.ps1`), or the `BRAGADESK_TEST_PG` environment variable. The connection string is never printed (errors show host:port and the source only). On first use: connect to the `postgres` maintenance database, drop leftover `bd_test_*` databases older than 24 hours, `CREATE DATABASE bd_test_{guid}`, `Database.Migrate()` (real migrations, never `EnsureCreated`). The name's guid is **version 7**, so its creation time is read from the name; only names matching `^bd_test_[0-9a-f]{32}$` with a v7 guid are ever dropped, never `bragadesk` or anything else. Drops use `DROP DATABASE … WITH (FORCE)`.
- **End of run:** a custom xUnit framework (`Postgres/PostgresTestFramework`, assembly attribute) drops the run database in `BeforeTestAssemblyFinishedAsync`, after the last test and before the run reports finished; a drop failure is reported as a run error. A process-exit handler is a backstop; the 24-hour cleanup covers crashed runs.
- **The API in tests uses its own `SetupDatabase`**; the factory only swaps the connection string (the DbContext registration is no longer replaced). Every `IClassFixture` factory shares the run database.
- **Unreachable PostgreSQL** fails every database test with one message saying what to check (service running, connection string or `BRAGADESK_TEST_PG`, CREATE DATABASE permission). Never skipped.
- **Bug fixed — timestamp precision:** `timestamptz` keeps microseconds, .NET keeps 100 ns ticks, so a create/edit response showed `CreatedUtc`/`UpdatedUtc`/`OccurredUtc`… with digits that a later GET did not have. The audit interceptor now truncates every `DateTime` it writes to whole microseconds (`AuditingSaveChangesInterceptor.TruncateToMicroseconds`).
- **Bug fixed — deal value sort:** values were ordered as `double` (a workaround from the old test database), which ties values that differ in the cents beyond ~15 significant digits (e.g. 9,999,999,999,999,999.98 vs .99). Now ordered as `numeric`.
- **Search is `ILIKE`** (`EF.Functions.ILike` with `Repositories/SearchPattern`): case-insensitive contains, with `%`, `_` and `\` in the term escaped so they match themselves. (The old `lower(x)` + `strpos` translation was already case-insensitive on PostgreSQL; ILIKE is the explicit form.)
- **New tests:** `SmokeTests` (full walk-through over HTTP: register, me, company, person, deal with value, outbound call, task, timeline, complete, won, login, refresh with CSRF header and Origin, logout); `PostgresBehaviourTests` (tag filter incl. another account's tagged rows, deal value sort with nulls last both ways, people search by company name, ILIKE everywhere + escaped wildcards, jsonb/`date`/`numeric`/`timestamptz` exact round-trip); `MigrationTests` now runs on PostgreSQL (no pending model changes, every migration applied to the empty run database, `Tags` columns are `jsonb` in `information_schema`, cleanup-name rules).
- No schema change (no migration).

### 1.16 Decisions made while building (batch 5 — import, primary contact, next step, views)
- **Packages:** `ExcelDataReader` 3.9.0 (MIT, Infrastructure only; architecture test) and `ClosedXML` 0.105.1 (MIT, integration tests only; its dependencies are MIT or Apache-2.0).
- **Migration `AddPrimaryContactAndProposalUrl`:** `People.IsPrimaryContact`, partial unique index `UX_People_CompanyId_PrimaryContact` (`"IsPrimaryContact" AND NOT "IsDeleted"`; the plain `CompanyId` index is declared explicitly so it is kept), `Deals.ProposalUrl` varchar(1000). No column length changed: every import maximum already fits.
- **Primary contact swap:** one transaction, two saves (clear the old, then set the new: PostgreSQL checks the unique index per statement), with the company row locked first so simultaneous swaps queue up. A person of the account who is not in the company is 422 `person_not_in_company`; another account's is 404.
- **DTOs:** `CompanyDto` gained `primaryContact` and `nextStep`, `PersonDto` `isPrimaryContact` and `nextStep`, `DealDto` `proposalUrl` and `nextStep`. Edits return them too. PUT on a deal replaces `proposalUrl` like the other optional fields (absent = cleared).
- **No N+1:** next steps and primary contacts are read for the whole page with one query each (`Repositories/NextSteps`; since batch 7b a company's main contact comes from `CompanyLinks`); a test pins the number of queries for 1 row and for 40.
- **Views** (`?view=neverContacted|waitingOnReply|activeDeal|customers`, `Repositories/CompanyViews`): contact = Inbound/Outbound activities of the company, its *current* people or its deals, as in the timeline. A reply at the same instant as our last message counts as answered. `view-counts` ignores `view` itself.
- **No new index for the views:** the queries are shaped so that they do not need one, nor statistics (rewritten in batch 7b, §1.19). A test with 1,500 companies guards this.
- **Import rules are pure code** in `Application/Features/Import` (`ImportCleaning`, `CompanySheetMapper`, `CompanyImportPlanner`); the file reader is behind `ISpreadsheetReader`, the database behind `ICompanyImportStore`.
- **Row reasons (stable):** `already_exists`, `duplicate_in_file`, `previously_deleted`, `invalid_row`; row `action` is an integer (1 create, 2 skip, 3 error). A row matching an earlier *skipped* row is a duplicate too; one matching only an *error* row is not. An invalid email or a too-long field makes an error row (never cut silently, except the note). Person title/LinkedIn without a name is ignored.
- **Confirm:** 409 `file_changed` when the hash differs; one import at a time per account (account row lock), so confirming twice at once creates the companies once.
- **File problems** are 422 `validation_failed` on `file`, with the message as `detail` too. An upload over Kestrel's own 30 MB limit is also 422, but only a client that waits for `100 Continue` can read it.
- **`tools/import.ps1`** (Windows PowerShell 5.1) handles the refresh cookie itself, because the cookie is `Secure` and the default URL is `http://localhost:5044`; it sends `Origin` = `-ClientOrigin` (default `https://localhost:4200`, must equal `Client__Origin`). Tested by `ImportScriptTests`: real `powershell.exe` against the API on a localhost port and the run's `bd_test_` database.
- **Sample files:** `seed/maple-county-prospects.xlsx` and `seed/cedar-county-prospects.xlsx`, 12 invented companies (one is in both files), `.example` domains and 555-01xx phones.

### 1.17 Decisions made while building (batch 6A — PWA)
- **Packages (PWA, npm):** Angular 22.3 with `@angular/service-worker`, Vitest 5 (with jsdom), `@playwright/test` 1.66, `@fontsource-variable/plus-jakarta-sans` (OFL-1.1, self-hosted). No UI library.
- **App name** lives only in `src/app/app-info.ts`; `scripts/apply-app-name.mjs` copies it to `index.html` and the manifest before every start and build.
- **No API response is ever stored.** The service worker caches the app's own files only (`ngsw-config.json` has no `dataGroups`). Lists shown again on Back come from memory (`core/live.ts`). A new version shows a toast with Reload.
- **Session:** the access token is in memory only. `localStorage` holds no secret: a hint that a session probably exists, the time a refresh started, and the theme. Refreshes never overlap, because the server treats a refresh token used twice as stolen: one at a time per tab, one across tabs (Web Locks), and a page reloaded in the middle of a refresh waits up to 1.5 s for it to land. Sign-out reaches the other tabs through BroadcastChannel.
- **New/changed endpoints (no schema change, no migration):**
  - `GET /auth/registration` (anonymous): `{ isOpen, passwordMinLength }`. The PWA hides Register when closed.
  - `GET /companies/tags` and `GET /people/tags`: every tag with its count. Not paged on purpose (they fill a dropdown).
  - `POST /activities/with-follow-up`: the activity and its follow-up task in one `SaveChanges`. Due `followUpOn`, else the account's today + `FollowUpCadenceDays`; default title "Follow up with {person, else company, else deal}". Refused (409 `do_not_contact`) for anyone who is Do Not Contact, whatever the direction.
  - `view-counts` gained `all`; `primaryContact` gained email, phone, LinkedIn and `doNotContact`; tasks carry `companyName`/`personName`; `GET /tasks?companyId=…&related=true` includes the tasks of the company's people and deals.
- **After every write** whatever is on screen loads again (`Api.changes`). Deleting a company or a person is the exception: its page is left at once and must not ask for the deleted record.
- **Dates** are shown and entered in the account's time zone, never the browser's. The Playwright browser runs in Asia/Tokyo so a mistake shows.
- **Main contact** is the wording on screen for the primary contact. Call, Email and LinkedIn use the main contact first, then the company.
- **https in development:** `mkcert` when installed (it is on the dev machine), else the ASP.NET Core dev certificate; files in `ssl/`.
- **`tools/dev.ps1`** reads its ports from the `https` profile and `Client__Origin`, and refuses to start when one is taken. It hides the `SHELL` variable from Angular, which otherwise stops to ask about autocompletion when started from Git Bash.
- **`tools/e2e.ps1`** refuses any database not named `bd_test_` + 32 hex digits (Playwright's config checks again), uses free ports, serves the production build (`tests/e2e/serve.mjs`), and raises the rate limits by environment variable for its own API process only. Screenshots go to `tests/e2e/screenshots/` (git-ignored).
- **`tools/backup.ps1`** writes `Documents\BragaDesk-backups\{database}-{date-time}.dump` (pg_dump custom format, checked with `pg_restore --list`); refuses a folder inside the repository.

### 1.18 Decisions made while building (batch 6B — board, activity, settings)
- **Packages:** `@axe-core/playwright` 4.14.1 (MPL-2.0, with `axe-core`, MPL-2.0), tests only. `@playwright/test` moved from the PWA to `tests/e2e`. Nothing new in the app or the API.
- **Migration `AddActivityIsImported`** (`Activities.IsImported`, default false): import notes had no mark, so the Activity screen could not hide them reliably. Existing ones are marked by their creation time, which equals their company's only when an import made both. New ones come from `Activity.CreateImportNote`.
- **Lists:** `?tag=a&tag=b` means ALL of them. `GET /companies/tags` and `/people/tags` take the list's own filters; a count is what would be left after choosing that tag too. `sortBy=bestContact`: a main contact with a phone, email or LinkedIn first, then otherwise reachable companies, then the rest and Do Not Contact ones, by name in each group. The API's default order is still name; the PWA uses `bestContact` for Never contacted. `CompanyDto.needsNextStep` is false for a company never contacted and without an open deal: "No next step yet" is not shown there.
- **Board:** `GET /deals/board` (`GetDealBoardQuery`): count, total, `withoutValue` and first cards of each stage, a constant number of queries. Won counts the last 30 days; Lost is never on it (`GET /deals?stage=6`). "Show more" is the same endpoint with `stage` and `page`. Totals add only values someone entered, and the screen says how many are missing.
- **Moving a deal:** the card moves at once (`withMoved`) and goes back with the reason if the server refuses. Dragging needs a mouse and 1200 px; "Move to" is everywhere. Under 1200 px one stage shows at a time.
- **PUT /deals/{id}** also takes `companyId` and `personId`: both absent = unchanged, otherwise both are replaced.
- **"Mark as customer"** is worked out in the PWA (`DealService.leadOf`): the deal's company, else the person's company, else the person. Asked once when the deal is won, and offered on the deal's page until done. Never automatic.
- **Amounts typed by people** (`core/money.ts`): anything ambiguous ("4.800", "12,5") is refused, never guessed.
- **Activity:** `fromDate`/`toDate` are whole days in the account's time zone; `imported=false` hides import notes; entries carry the company, person and deal names.
- **Settings:** PUT `/account/settings` takes an optional `accountName`. `PUT /auth/me` changes the user's name.
- **Change password** (`POST /auth/change-password`): a wrong current password counts toward the lockout; same rate limit as sign-in; ends every refresh token and starts a new session here. Access tokens already given out elsewhere keep working until they expire (15 minutes at most). In the PWA it runs inside the cross-tab refresh lock.
- **Themes:** `bd-theme` (absent = match the device) and `bd-contrast` in `localStorage`, applied by the script in `index.html` before the first paint. High contrast is a second attribute (`data-contrast`) over any theme.
- **Logging** (rule in §7): exceptions are logged through `SafeException.Describe` (types, SQL state and stack, never messages, which can quote data). `LogPrivacyTests` runs real requests and searches the log.
- **An output must not have the name of a DOM event** (`change`, `input`…): the parent then also gets the browser's own event.
- **The 66 tests reported in batch 6A** were 58 plus the 8 that only take pictures (`-Screenshots`). The summary line now says when those are included.

### 1.19 Decisions made while building (batch 7 — Today, templates)
- **Packages:** none added.
- **Migration `AddTodaySnoozesAndTemplates`:** tables `Snoozes` and `MessageTemplates`; `Accounts.DailyNewContacts` (5), `FocusTags` (`[]`), `PostalAddress` (null); `Tasks.IsFollowUp` (false). It marks existing follow-up reminders: those created in the same instant as an activity with the same links.
- **Endpoints:** `GET /today` (the whole page), `GET /today/count`, `POST /today/snooze|end-snooze|skip`; `/templates` (CRUD, `POST /starters`, `GET /{id}/message`); `POST /activities/opt-out`. New code `templates_exist` (409). New settings fields are optional in the PUT: absent = unchanged, empty = cleared.
- **Facts are read whole, rules run in memory:** `TodayRepository` makes a fixed number of queries, whatever the data. The engine also says who may be suggested as a new contact (`TodayEngine.NewContacts`); asking PostgreSQL that again was the slowest part of the page. A test guards the time with 1,500 companies and 5,000 activities.
- **Whose activity it is:** the company's, its person's company's, or its deal's company's. A reply in the same instant as our message answers it.
- **One person's opt-out does not silence their company:** their contacts, deals and reminders are ignored, the rest of the company stays.
- **"Nothing new" on a deal** looks at changes to the deal, activity on it, and activity with its company or person that belongs to no other deal.
- **Focus tags mean ANY of them**, unlike `?tag=` on lists, which means all.
- **"Skip for now" is a snooze** with its own reason, so anything that happens brings the company back.
- **"Asked not to be contacted"** (`/activities/opt-out`) logs the contact, sets Do Not Contact and completes the open `IsFollowUp` tasks in one save. For a person at a company, the whole company is included unless the box is cleared. Tasks the user wrote stay.
- **Messages:** the email footer comes apart from the text, so editing cannot remove it. *(What an empty name or company becomes, and what the footer says, changed in batch 9A-2: §1.22.)* Over 2,000 characters (`MAILTO_MAX`) the text is copied and the email opens with only its subject. Text is copied before anything opens: once the page is not in front, the browser refuses to copy.
- **Starter templates** are data: `Infrastructure/SeedData/starter-templates.json`. They make no claims about the company.
- **`PersonDto.needsNextStep`** is false for a person never contacted and without an open deal, as for companies.
- **Speed without statistics (batch 7b).** Until PostgreSQL has analyzed a table it expects an account to have about one row in it, so it joins with nested loops that read the whole account again for every row. Today took 0.5 s measured alone and 2.9 s in the test run that failed; waiting-on-reply took up to 2 s, page 50 of the activity 3 s. No index, no migration and no more queries per page of companies, people or deals: the queries no longer give it a join to get wrong.
  - **Next step, "in contact" and main contact of a page of companies:** the page's people and deals first (`Repositories/CompanyLinks`), then tasks and activities by id, one table at a time.
  - **Company views:** the ids behind a view are worked out first (`CompanyViews.LoadViewSetsAsync`: history grouped in one pass, put together in memory), then the companies are filtered by id.
  - **Names on deals, tasks and activity:** read by id after the page (`Repositories/RecordNames`; for deals together with their next steps), never as a lookup inside the paged query, which also runs for every row skipped.
  - **People:** the page first, then its companies. Filters that depend on the company ask "is it in this set of companies".
  - **After a confirmed import** `ANALYZE` runs on Companies, People and Activities, outside the transaction (`ICompanyImportStore.RefreshStatisticsAsync`). A failure is logged and the import stays a success.
- **End-to-end:** `quietScreens` in `screens.ts` covers Today when empty, caught up, with one item and done for the day.

### 1.20 Decisions made while building (batch 8 — AI quick capture and drafts)
- **Package:** `Anthropic` 13.25.0 (the official SDK, Apache-2.0; its dependencies are MIT), Infrastructure only (architecture test).
- **Migration `AddAiUsageAndSettings`:** table `AiUsages`; `Accounts.AiEnabled` (false), `AiDailyCapUsd` (1), `AiMonthlyCapUsd` (10), `AboutMyWork` (null), `NeverUseWords` (`[]`).
- **AI is off until the owner turns it on in Settings:** customer data goes to an outside service only by choice.
- **Models live in config only:** capture `claude-haiku-5-5`, drafts `claude-sonnet-5-6`. A model must have a price in `seed/ai/prices.json` (built into Infrastructure), otherwise AI counts as not set up. Prices were read from Anthropic's page on 2026-12-23; check them again when changing a model.
- **`AiRunner` is the only way to the AI:** switch and caps, ask, strict check in our code, one repair, record. A provider failure is not asked again. The SDK's own retries are off, so every call is recorded. A call that has started is never cancelled with the request, because it is paid for.
- **`AiUsage`** keeps feature, model, outcome, tokens and cost, never text. A timeout is recorded at the most it can have cost (`IsEstimate`). Day and month are the account's. A call already running can pass a cap by its own cost.
- **Codes:** 409 `ai_off`, `ai_not_set_up`, `ai_daily_cap`, `ai_monthly_cap`; 503 `ai_failed` (new `ErrorType.Unavailable`).
- **Rate limit:** 15 per minute per user (`RateLimiting__AiPermitLimit`). `UseAuthentication` therefore runs before `UseRateLimiter`.
- **Endpoints:** `POST /capture/propose` (saves only the usage row), `POST /capture/confirm`, `GET /capture/deals`, `GET /ai/status`, `POST /templates/{id}/draft`.
- **What is sent, capture:** the typed text, and nothing from the account. **Drafts:** channel, the template with its placeholders unfilled, first name, company name, About my work, the instruction, the words never to use, and the last 5 activities that are not import notes (date, type, direction, up to 600 characters each). A repair also sends the refused answer and what was wrong with it.
- **Our code decides, in `Domain/Capture`:** `ContactMatcher` (whole words of the name; one match is used, several are asked, none is offered as new), `MoneyWords` (one clear amount that is also in the text; a range is no amount), `DateWords` (words → day; vague or misspelled → empty, and the screen asks), `Verbatim` (phones and emails). `DraftChecks` in `Domain/Messages` checks drafts.
- **Confirm** sends each part through its normal command inside one transaction, so the rules exist once. It takes nothing from the AI, only what the user sent back.
- **The user's text is never lost:** if AI can't be used, the normal log panel opens with it. It is kept in `sessionStorage` (`bd-unsaved-text`) with the user's id until saved or signed out, so it survives a reload or an ended session.
- **"Looks right" waits** until the contact's open deals are loaded; otherwise a fast click could add a second deal.
- **`Dev__FakeAi`** uses `Infrastructure/DevFakes`, compiled in Debug only. `ReleaseBuildTests` proves a Release build does not have it, and a Release build refuses to start with the setting on. `tools/e2e.ps1` therefore runs a Debug API, without a key.
- **`tools/ai-check.ps1`** is the live test (37 captures since batch 8b, 5 drafts, made-up names, no database, asks before spending). Its cases (`tools/ai-check/Cases.cs`) are also run by a unit test with perfect answers, so a wrong expectation costs nothing.
- **After the first real check (batch 8b, 19 of 30 as expected).** No package, no migration, same schema for the AI.
  - **Approximate amounts were lost by the AI, not by our code:** the instructions said to return nothing for a "vague" amount. Our code did refuse "a budget of five thousand", "some five thousand" and Spanish amounts; it reads them now.
  - **`Domain/Capture`:** `MoneyContext` (what an amount is for: the nearest word in its part of the sentence decides), `SpanishNumbers`, `ContactWords` (who acted, from the verbs), `AnswerWords` (not now, clear no, stages a new deal may start in), `Verbatim.HasName` and `Sender`. `CaptureReader` applies them after the AI.
  - **`ContactWords` overrules the AI** only when every verb points the same way, or when the AI says "note" and the text tells of a contact. When both sides act, the AI's answer stays.
  - `CaptureReading.AskValue` is the amount to ask about. An update that changes nothing is dropped. In doubt an amount is taken for a partial payment: a missing value is seen, a wrong one is not.
  - **The PWA** keeps such an amount in `DealForm.offered`; ticking it only fills in the value. A value typed by hand counts as ticked.
  - **The check** scores in `tools/ai-check/Scoring.cs` (unit-tested): a wrong value, a missed opt-out, and Internal where there was contact always count. `-Repeat 3` shows what changes between runs. A failure prints the AI's own answer, so it is clear whether the AI or our code was wrong.
- **Menus** (`shared/menu.ts`) render and move the focus in the same step as the key press. Before, Enter followed at once by Tab really lost the focus.

### 1.21 Decisions made while building (batch 9A — sending email)
- **Packages:** `MailKit` 5.2.0 (MIT, with `MimeKit.Core`, MIT), Infrastructure only (architecture test); `SmtpServer` 11.1.0 (MIT), integration tests only. Data Protection comes with ASP.NET Core.
- **Migration `AddMailboxesAndSentEmails`:** tables `Mailboxes` and `SentEmails`.
- **Password:** encrypted with Data Protection, for that user only (`API/Security/MailPasswordVault`). Its keys are in `DataProtection__KeysPath`: a full path outside any git repository, required outside Development. Without it Settings says that email can't be connected; the rest works. The keys and a database backup belong together: with one missing, the password is typed again. No DTO has a field for it. A saved password is kept only for the same username and servers, so it never goes to a server it was not typed for.
- **Connections:** encrypted from the start or upgraded before the sign-in, always with the normal certificate checks; only an unreachable revocation service is let through. Standard ports only (465, 587; 993, 143). Outside Development the address a server name leads to is checked, and that very address is connected to, so private, loopback and link-local ones are refused however they are written.
- **`EmailSender` is the only way an email leaves the app.** In this order: a used key only gets its answer; every check; save it as Sending, one at a time per mailbox (row lock: key, daily limit and recent email are checked inside it); send once; save how it went.
- **Unknown** = the message was handed over and no answer came. Everything before that is Failed. The user chooses "It was sent" (then it is logged) or "Send again" (a new key; the old one becomes Failed and stops counting toward the limit). The question stays above every page until answered.
- **Accepted is saved first,** then status, activity and follow-up task in one transaction. If that fails, `EmailRecoveryService` does it on the next start. Recovery never sends: an email still "Sending" after 5 minutes becomes Unknown.
- **Sent folder copy:** by IMAP after the email is recorded. A failure is a small notice.
- **Do not contact** is checked for the person, their company, and anyone else in the account with the same address.
- **Codes:** 409 `mail_not_set_up`, `mailbox_not_connected`, `mailbox_password_needed`, `recipient_changed`, `daily_email_limit`, `emailed_recently`, `email_key_used`, `email_not_unknown`, `do_not_contact`; 422 `no_email_address`, `unsafe_address`. A refusal by the mail server is not an error of the API: it is an answer with status Failed.
- **Endpoints:** `/mailbox` (GET, PUT, DELETE, `/suggestion`, `POST /test`, `POST /test-email`); `/emails` (`GET /compose`, POST, `GET /by-key/{key}`, `/unknown`, `/{id}`, `POST /{id}/was-sent|send-again`). Rate limit `RateLimiting__MailPermitLimit`, 20 per minute per user.
- **What the AI sees of a sent email:** its activity, like any other: date, type, direction and the summary "Sent an email: {subject}". Never the message or an address.
- **In the PWA** the message being sent stays in `sessionStorage` (`bd-unsent-email`) with its key until the outcome is known, so a reload or a lost answer asks for the outcome instead of sending again.
- **`Dev__FakeMail`** is a made-up mail server, compiled in Debug only like `Dev__FakeAi`. `tools/e2e.ps1` uses it. The script also takes its database server from `BRAGADESK_TEST_PG` when that is set, like the integration tests.
- **Tests never reach a real mail server:** integration tests refuse any mail unless they start the in-process one (`tests/BragaDesk.IntegrationTests/Email/MailLab`).
- **A disabled main button** lost its look under the mouse; found by the new screens, fixed for all.

### 1.22 Decisions made while building (batch 9A-2 — templates, footer, observation)
- **Packages:** none added.
- **Migration `AddObservationsAndMessageSettings`:** the observation columns on `Companies` and `People`; `Accounts.WhatWeDo`, `Website` (null), `OptOutSentence` (the standard sentence, as a literal); `MessageTemplates.UseAsWritten` (false). Existing templates are not changed.
- **One check for every way out** (`Application/Features/Messages/MessageCheck`), used by `EmailSender` and by `POST /messages/check` (copy, own mail app). In this order: missing pieces, any other placeholder left, an old observation, a used one, words to never use. The answer of `/messages/check` is the complete text, and the PWA hands over that text, not its own.
- **Codes, all 409:** `message_incomplete` (with `missing`, integers of `MessagePiece`), `observation_old`, `observation_used`, `words_to_avoid` (with `words`), `footer_changed`, `template_as_written`. 422 `observation_from_company` for a person who has a company. `postal_address_missing` is gone. `observation_used` and `words_to_avoid` are questions: `observationAgain` and `wordsAnyway` answer them. `observation_old` has no such answer; only "Still true" or a new text.
- **`seenFooter`:** the PWA sends the footer it showed, and the server refuses if it is no longer that one. So what was seen is what is sent.
- **Endpoints:** `GET /messages/context` (footer, observation, what is empty) is the only place the PWA gets a footer from; `POST /messages/check`; `GET|PUT /companies|people/{id}/observation`, `POST …/observation/still-true`.
- **An unfilled placeholder stays in the text** and is what "missing" means. The server never guesses from a blank.
- **Used** is decided by the server: the saved observation is in the subject or the text of an email that went out. It is marked in the same transaction as the activity, so "It was sent" and the recovery after a restart mark it too. For copy and the own mail app, `usedObservation` on the logged outbound activity marks it, if the text is still the saved one. A message logged later through the normal panel does not mark it.
- **"Send again"** after an unknown outcome asks nothing a second time, but still checks for missing pieces.
- **The AI never gets the observation:** where it appears in an earlier activity (a subject can repeat it), it is replaced by "…". `{WhatWeDo}` and `{Website}` stay as placeholders in what is sent, and a draft may use them only when its template does.
- **An older template with its own address or opt-out sentence** gets a note in Settings (`EmailFooter.IsAlreadyIn`). This guess is for that note only; it never decides about the footer.
- **`tools/dev.ps1`** puts a missing `launchSettings.json` back from `%USERPROFILE%\BragaDesk-launchSettings-copy.json` and says so (`Restore-LaunchSettings`; never overwrites). Without a copy it makes a new one (§1.31).
- **In the end-to-end tests** the 60-day question is shown by changing the date in the answer of `/messages/context`; the 60 days themselves are tested in the unit and integration tests, with a fixed clock.

### 1.23 Decisions made while building (batch 9B — usability, reading replies)
- **Packages:** none added.
- **Migration `AddReplies`:** tables `MailPositions` and `ReceivedEmails`; `Activities.IsNoContact` (false); when an address failed (`Companies`, `People`); when an email came back and the server's own Message-ID (`SentEmails`); the last check and its problem (`Mailboxes`).
- **Why windows closed:** `bd-modal` took a press on the `<dialog>` itself for one outside it. The `<dialog>` is also what scrolls, so its scroll bar counted as outside. The test browser hides scroll bars; `windows.spec.ts` shows them.
- **Email buttons** in lists open "Write message" with a mailbox connected. Without one they first explain, then offer Settings or the user's own email app.
- **A postal address without city, state or ZIP** gets a warning in Settings (`core/postal-address.ts`), never a refusal.
- **What a check does:** headers first, the text (at most 512 KB) only of what is kept. The first time it looks back to the first email sent, at most 30 days. Afterwards from the last UID. When UIDVALIDITY changes it starts again 2 days before the last check, and knows by Message-ID what it has. Position and messages are saved in one transaction, under a lock on the mailbox, only if nobody moved the position meanwhile; so two checks at once save everything once.
- **Who it is:** the contact with that exact address; with several, the one we wrote to; otherwise it asks (`WhoIsIt`). An answer from an unknown address goes to the company we wrote to and offers "Add this person".
- **The activity has neutral words** ("Replied by email", "Sent an email from another program"). What they wrote, the subject included, is only in `ReceivedEmails`, so neither other users nor the AI ever get it.
- **Limits:** 20,000 characters each for the new and the quoted text, 20 file names.
- **Times:** mail servers give whole seconds and have a clock of their own. A reply is never dated before the message it answers, and the same for our answer from another program; a reminder up to 5 minutes newer than the reply is closed too. The reminder made with an email that came back does not count as a new plan.
- **The opt-out covers the whole company.** Undo gives back exactly what it changed; reminders that the reply itself closed stay closed.
- **Failures:** only permanent ones about a message of ours. A full mailbox or a refusal (5.2.2, 5.3, 5.6, 5.7) means "it didn't arrive" and does not mark the address. Delays are ignored.
- **`ReplyCheckService`** checks every connected mailbox in the background, as its own user (`ActingUser`, read by `HttpTenantContext` only when there is no request). It only reads; it never sends.
- **Endpoints:** `GET /replies/news`, `GET /replies/{id}`, `POST …/seen|contact|person|stop-writing|undo-opt-out`; `POST /mailbox/check`; `DELETE /mailbox?deleteMessages=`; `answersId` on compose, send, `/messages/context` and `/messages/check`. New code 409 `already_answered`.
- **In the PWA** `ReplyService` asks for news every 10 seconds (every 60 when the page is hidden and notifications are on). The notice stays until closed. Browser notifications are off by default (`bd-notify` in `localStorage`) and say who, never what.
- **Today** leaves out "Email" next to "Reply", and for an address that doesn't work.
- **`Dev__FakeMail` also answers:** words in the sent text say what comes back at the next check: `[mail reply: …]`, `[mail other: …]`, `[mail automatic: …]`, `[mail bounce]`, `[mail elsewhere]`.
- **Test samples:** `tests/BragaDesk.UnitTests/Replies/Samples/*.eml`, made up, in the form Gmail, Outlook and iPhone write.
- **Known gap:** an answer whose outcome stayed unknown, then "Send again", and that fails, opens again as a new message, outside the conversation.

### 1.24 Decisions made while building (batch 9C — first use, help, README)
- **Packages:** none added.
- **Migration `AddWelcome`:** `AspNetUsers.IntroductionSeenUtc` and `GettingStartedHiddenUtc`, `MessageTemplates.CheckedUtc`. All empty, so existing users see the introduction once; templates that were changed before count as checked.
- **Connection string:** `ConnectionStrings__DefaultConnection` everywhere. `ConnectionStrings__Default` is read only when the new one is missing (API, `ef.ps1`, the other scripts, the integration tests).
- **Endpoints:** `POST /auth/me/welcome` (`part`: 1 introduction seen, 2 "Getting started" hidden), `GET /today/getting-started`, `GET /account/settings/help-numbers`.
- **"Getting started" is read from the data, never stored:** name and address, a connected mailbox, a template somebody saved, a company, an outbound contact. Only "hidden" is stored, per user.
- **Help is text, not code:** Markdown files in `src/app/help`, bundled as text by the loader in `angular.json` and loaded only when needed. `screens.md` (one part per page or window), `words.md` (one per small "?"), `topics/*.md`. Keys in `help/keys.ts`. Our own small Markdown reader (`help/markdown.ts`): no HTML, so nothing in it can run.
  - **bold** = the exact text on the screen. `[text](help:topic)` and `[text](/settings#email)` are links. `{app}` is the app's name.
  - **Numbers are never typed:** `{followUpDays days}` is filled from `help-numbers` and becomes "1 day" when needed. A new number goes into `HelpNumbersDto`.
- **Tests** (`help/help.spec.ts`): every page, window and word has its text and no text is left over; links lead somewhere; **bold** names are in the app's code; no typed numbers; short sentences; nobody's name. `themes.spec.ts` checks the "?" on every screen in the browser.
- **The panel and the small "?" open over a window** and lose nothing. Escape closes only what is in front (`core/layers.ts`), and the focus goes back to where it was. Over a window, links to other pages are plain words.
- **The sign-in and register pages have the panel too,** without the topics: those need the numbers of an account.
- **No type is chosen in "What happened?"** unless a Call, Email or LinkedIn button opened it.
- **"Saved to …"** (`core/saved.service.ts`) has "See it" only when that page isn't the one on screen.
- ~~"Check now" is on Today and Activity~~ Since batch 11 they only say when it was (`shared/check-line.ts`); the button is in the menu (§1.33). "Check now" is still in Settings → Email.
- **Pictures** of the introduction (`public/help`) and the README come from `tests/e2e/pictures.spec.ts`, with invented data. Make them again after a change of those screens.
- **In the end-to-end tests** the `account` fixture has seen the introduction; `test.use({ newcomer: true })` gives one that hasn't.
- **The help never names** who made the app or whom it was made for. Who made it is on the About page and in the README (§1.25).

### 1.25 Decisions made while building (batch 9D — import screen, ready to be public)
- **Packages:** none added. **No migration.**
- **Endpoints:** `POST /import/companies/columns` (sheets, columns with an example and a suggestion), `/preview` and `/confirm` with the optional `sheet` and `mapping`, `/errors` (a .csv). `GET /companies`, `view-counts` and `tags` take `importedFrom` and `importedTo`.
- **`mapping`** is JSON: column number (from 0) → `ImportField`, for example `{"0":1,"3":14}`. A column left out is not imported. Wrong ones are 422 on `mapping`; an unknown sheet is 422 on `sheet`.
- **The old format is unchanged, with and without a mapping.** A column whose name it knows keeps its own rule (Segment, People confidence, the labelled lines of the note) while its meaning is not changed on the screen. `OldFormatTests` compares every sample row with `old-format.json`, written by the code before this batch. Never write that file again to make a test pass.
- **Suggestions** (`ImportColumns`) come from the column's name; the values only decide against a wrong one. Not sure = Don't import, except text worth keeping, which is a note.
- **Several people in a row:** details go to the person with the same number, else to the one before them. First and last name in two columns are joined. What has no place (a second phone, details without a person) goes into the note: nothing chosen is lost silently.
- **Errors .csv:** the original columns plus "What to fix". A cell that Excel would run as a formula gets a space in front.
- **"See the new companies"** is the list filtered by Source = Import and the time they were saved. Nothing is stored for it.
- **Several files** are saved one after the other, each all or nothing. The file is read into memory when it is chosen, so saving it in Excel meanwhile changes nothing.
- **Version** 0.9.0, in `app-info.ts` with the author, the links and the notice; `scripts/apply-app-name.mjs` copies it to `package.json` and `Directory.Build.props`.
- **License:** PolyForm Shield 1.0.0, the text of the official repository (tag 1.0.0) without a changed word, plus our Required Notice. Say "free, with the full source code", never "open source". Pull requests are closed for now (§1.26).
- **Everything in the repository is invented:** names ending in `.example`, phones 555-01xx, ZIP codes 28000, 28001 and 00000. Where a real mail provider is needed the address is `made-up@`.
- **`tools/public-check.ps1`** looks at every file git would publish, inside the .xlsx files too, and lists the pictures for a person to look at. `PublicFilesTests` runs the check for the former name with `dotnet test`. It looks at the files of today, not at the history of git.

### 1.26 Decisions made while building (batch 9E — small text and sample-data fixes)
- **Packages:** none added. **No migration.** The app behaves as before.
- **Pull requests are closed for now.** Only Luis Bragagnolo changes the code. Anyone may fork it under the license. Said in `CONTRIBUTING.md` and the README section "Bugs and ideas". Security problems are reported privately on GitHub, never in an issue.
- **Sample files:** the groups are `1-North`, `2-East` and `3-West`, as sheet names and in Segment. "Why contact" holds harmless invented facts. New sample notes never judge a business and never say why it was picked.
- **Any group name is accepted** (`ImportCleaning.SegmentTag` only drops a leading number). No code may treat one specially; `ImportEndpointsTests` covers it with invented names.
- **`old-format.json`** had only these sample texts replaced, by hand. It was not written again by the code, and the rule in §1.25 still holds.
- **The contact in samples and help is "Odette"**, the user "Sam" or "Pat". The author's name is only in the credit, the license notice and the copyright.

### 1.27 Decisions made while building (batch 10A — who did it, who is in charge)
- **Packages:** none added.
- **Migration `AddWhoDidItAndInCharge`:** the user columns of §1.5 on `Activities`, `Tasks`, `Companies`, `People`, `Snoozes`, and `AspNetUsers.TodayShowsEverybody`. In an account with exactly one user, that user did everything except import notes, and is in charge of whoever they contacted. With two or more, everything stays empty: never guessed.
- **With one user nothing shows and nothing is asked:** no names, filters, questions or team help. The PWA decides by `AccountService.isTeam()` (`team` in `GET /auth/me`), the server by the account's users.
- **Users are not tenant-filtered,** so teammates are read only through `ITeamStore`, which takes the account from the token. A user id of another account is 404 `not_found`, and as a filter it matches nothing.
- **In charge by itself:** the first outbound contact that counts (`ContactRules`) sets it when there is nobody, together with the activity. Setting it on a person with a company is 422 `in_charge_from_company`.
- **Endpoints:** `PUT /companies|people/{id}/in-charge`, `PUT /tasks/{id}/assigned-to`, `PUT /today/view`, `GET /messages/contact-check`. Filters `?inCharge=me|nobody|{id}` and, on activities, `?by={id}`. Feature "Team" is in `ModuleGuardConventionTests`.
- **The question** is one pure rule, `Domain/Contacts/ContactQuestion`. Its answer carries `seen`, a stamp of what the user said yes to. Send, copy and "Send again" pass it on as `seenContact`: the same thing is not asked again, something new is. So a yes at "Write message" also covers Send.
  - It is the existing 409 `emailed_recently`, with `team`, `seen` and `when`. `evenIfRecent` answers only for the user's own email, never for a teammate.
  - Answering a message, or sending the same one again, asks only about what a teammate did after it.
  - A call and a later message are two contacts, so each asks. If the check can't be made, nothing opens and a notice says why.
- **Two people pressing Send at once:** `ITeamStore.WaitForTurnAsync` lets one email per account through at a time (an advisory lock until the end of the transaction), and the question is asked again inside that lock (`EmailSender`), before the email is saved as Sending. The email of the first is already seen by the second while it is on its way.
- **Snooze is per user:** what one puts off stays on the other's list.
- **What a teammate sees of email** is as before: the text of a sent email yes, the text of a reply never.
- **AI:** a teammate's name in the text or in earlier activity goes out as "a colleague" (`Domain/Capture/TeammateNames`). When the text names one, the confirmation starts empty at "Who does it" and the user must choose. The AI has no field for a teammate.
- **Help:** a line that starts with `{team}` is shown only to a team, but the topic "Working as a team" is there for everybody since batch 10B.
- **Bug fixed — signed out by a quick reload:** a page reloaded in the middle of a refresh has that request aborted, and its `finally` could still remove the mark that makes the next page wait (§1.17). The next page then used the old refresh token, which ended the session. The mark now goes only when the server answered.
- **`GET /today` makes one more query** (the account's users), whatever the data.
- **Second user in the browser tests:** the `ana` fixture joins with a real invite (since batch 10B). `teamScreens` has the screens of a team.

### 1.28 Decisions made while building (batch 10B — invites, roles, people who leave)
- **Packages:** none added.
- **Migration `AddTeamLinksAndDeactivation`:** `AspNetUsers.DeactivatedUtc` (empty: everybody stays active) and the table `TeamLinks`. No existing row is changed.
- **Who can do what:** a member works with everything, and has their own mailbox, name and password. Only a manager invites, removes, changes roles, changes account and AI settings, imports (all four endpoints, so `tools/import.ps1` needs a manager too), and deletes companies, people and deals. Templates are for everybody, as before.
- **A member deletes only the activities they logged and the tasks they wrote.** A task given to them can be done, not deleted. When nobody is known as the author (import notes, old rows) only a manager can.
- **`[ManagerOnly("…")]`** on the request, checked by `ManagerGuardBehavior`, with the role read from the database, never from the token. 403 `owner_only`; deleting what is somebody else's is 403 `not_yours`. It runs after validation, so wrong input is 422 even for a member.
- **A removed user is refused on the next request:** `API/Security/ActiveUserCheck` looks the user up on every request with a token, also when the user no longer exists (401). Tests that need a token therefore need a real user.
- **Links:** 32 random bytes, only in the answer that makes the link and in request bodies, after the # in the address (`/join#…`, `/reset#…`). Never in a list, an error or the log. One answer for expired, used, cancelled and invented: 404 `auth.link_not_valid`. Anonymous endpoints share the sign-in rate limit.
- **An invite is one row per email:** a new link replaces the hash, and inviting an expired one again reuses the row. Expired invites don't count toward the 25.
- **An email that has a user:** the manager is told only when that user is, or was, on their own team. The person with a valid link is told in every case (409 `auth.email_taken`). A removed user can't join another account with that email.
- **Codes, all 409:** `team_full`, `already_on_team`, `already_invited`, `last_manager`, `not_yourself`, `members_only`.
- **Same moment:** changes to a team and the use of its links wait for each other (`WaitForTeamAsync`, an advisory lock per account until the end of the transaction), so one invite makes one user, and one manager always stays.
- **Removing** is one transaction: customers and open tasks to a teammate or nobody, mailbox password deleted, refresh tokens revoked, their snoozes deleted, the links they made and a link for their own password cancelled. Saved replies stay, for them only. **Bringing back** keeps the role and the old password; customers are not given back.
- **A manager may become a member** while another manager remains. That also cancels the links they made. Nobody removes themselves.
- **A link for a new password** is for members only. Changing the password, or becoming a manager, ends it. Using it signs out every other device. Known limits: whoever makes the link could open it themselves (then the member's old password stops working, so they notice), and the only manager of an account can't get one in the app (since batch 10C: `tools/reset-password.ps1`).
- **Endpoints:** `/team` (GET; `/invites`, `/invites/{id}/new-link`, `/members/{id}/role|remove|bring-back|reset-link`), `/auth/invite/open|accept`, `/auth/reset/open`, `POST /auth/reset`. `GET /auth/me` has `leftTeam`: names of people who left, for the history only.
- **The screen follows by itself:** `AccountService.lookAgain()` asks for `/auth/me` every 30 seconds and when the window gets the focus. The PWA decides by `isManager()`.
- **On `localhost`** the window with the link says that it opens only on this computer.
- **A member** gets an introduction of their own (`MEMBER_CARDS`), and "Getting started" without the address. Where a message needs something from Settings, it says "ask a manager".
- **A new endpoint needs a rule** in `EveryEndpointTests` (what a member gets; a removed user always gets 401), or the test fails.
- **Bug fixed — a test that could not fail:** `Another_accounts_contacts_are_never_matched_nor_sent` now looks at what is really sent to the AI.

### 1.29 Decisions made while building (batch 10C — ready for a server)
- **Packages:** none added. **No migration.** Nothing was deployed. Never write which hosting company is used, nor any address, name or path of the real server.
- **What only a server does depends on `ASPNETCORE_ENVIRONMENT=Production`:** https only, HSTS, log files, the strict check of the settings. Development is unchanged.
- **HTTP pipeline:** VisitorAddress → ResponseHeaders → exception handler → (Production: HttpsOnly, HSTS) → status pages → static files → FinishWrites → TablesGate → routing → CORS → PwaFiles → authentication → rate limiter → authorization. All in `API/Hosting`.
- **One site:** the API serves the PWA when `wwwroot/index.html` exists. Under `/api` an unknown address is a 404 in JSON (also without a sign-in; it was a 401), an address with a file extension that isn't there is a 404, any other page address gets `index.html`.
- **Caching:** a name with a fingerprint is kept for a year; every other file is `no-cache, no-transform`; every other answer is `no-store`. `no-transform` because the service worker compares the page with its fingerprint. A page whose code is gone after an update is loaded again, once (`core/lazy-pages.ts`).
- **Content policy:** scripts only from the site, plus the one script inside `index.html` by its SHA-256, worked out at the start. Styles may be inline: Angular puts the styles of its components into the page, and a page kept by the service worker can't have a new nonce. `inlineCritical` is off in `angular.json`, because it adds an inline event handler. **A new inline script or an outside address will be blocked: the end-to-end tests run under these headers.**
- **Visitor's address:** `CF-Connecting-IP` counts only when the connection comes from `Proxy:Networks`. `X-Forwarded-For` is never read. IPv6 is limited per /64. A range that covers everybody is refused.
- **No redirect loop:** `X-Forwarded-Proto: https` stops the redirect whoever sent it. Whoever lies only skips their own redirect.
- **Settings:** wrong ones are listed all at once, by name, in `logs/start-problem.txt`; the log is `logs/log-(date).txt` (14 days, 5 MB a day, no exception messages). `Logs__Folder` moves both.
- **Database:** on a server 10 connections (`Database__MaxConnections`), and `SSL Mode=Require` to another computer unless the string says otherwise. For a session pooler, not a transaction pooler.
- **`publish.ps1`** writes the settings file into `web.config`, checks the folder (`Find-PublishProblems`) and deletes it when something private is in it. It refuses the signing key of this computer.
- **Tables:** *(changed in batch 10E: the app updates them itself, §1.31.)* While they don't fit, every call of the API gets 503 `database_outdated`, with one text for everybody: nobody can sign in then, so a manager can't be recognized. It asks again after 5 seconds. Newer tables are only a line in the log.
- **`migration-script.ps1`** (since batch 10E only for whoever sets `Database__UpdateAtStart=false`) adds a missing ";" at the end of hand-written SQL. Without it, eight statements of two old migrations are not valid inside the blocks of the file.
- **A write that arrived is finished** (`FinishWrites`), also when the page was closed or loaded again at once: the screen already showed it as done. Without a proxy in between, the server hears of that and would cancel the save. Only reading is cancelled.
- **Sleeping:** `CutOffTests` stops the app, and cuts its database connection, just before replies are saved; the next start saves each once. Disconnecting a mailbox and deleting its messages is now one transaction.
- **Mailbox keys** are tried for real at first use. If Windows can't lock them, or not on Windows: 409 `mail_not_set_up` with its own text, nothing saved, tried again after a minute.
- **`reset-password.ps1`** makes a `TeamLinkKind.ServerReset` link: any active user, 1 hour, once. No endpoint makes one. A change of role or password ends it.
- **First download:** the windows for "What happened?", logging and messages load when needed, fetched while the browser is idle; the other pages 1.5 seconds after the first (`LoadSoon`). 547 kB before, 404 kB now.
- **First page:** "Opening…" is in `index.html` and in `app.ts`; after 4 seconds it says that the server was asleep.
- **`e2e.ps1`** lets the API serve the PWA, like a server. `-Published` publishes for real and tests that folder in Production. It is not part of the normal run. `-Workers` sets how many tests run at the same time; with `-Repeat` it finds a test that fails only sometimes.
- **Bug fixed — "This was not sent yet" about an email that did go out:** a page reloaded while the server was still checking the message asked for the outcome before the row existed. `EmailsArriving` (in memory, so for one running copy of the app) knows the messages that arrived and are not saved yet, and `GET /emails/by-key/{key}` waits for them. The page also keeps the same key when the message comes back to be sent, so pressing Send again can't send it twice.
- **Bug fixed — typed text lost in Settings → Email:** the form fills itself once, from the first answer about the mailbox, and never again.
- **Bug fixed — Continue pressed at once with the AI off:** "What happened?" now waits until it knows whether the AI is on (`AiService.known`). Before, it asked the server, which refused.
- **The axe tests go in parts:** one that takes over 100 seconds in a complete run gets split; its limit is not raised. The later parts open the earlier screens without checking them.
- **Team is a main menu item** (`/team`, for everybody, also alone). `/settings/team` goes there. On a phone each of the six items is as wide as its word needs, at least 44 px, and they share the rest: they fit at 320 px.
- **What the team is doing:** `GET /team/work`, rules in `Domain/Common/TeamWork` (7 days of the account's calendar, today included; the last 10). A fixed number of queries, whatever the number of people; `TeamSpeedTests` has 25.
  - **It is there to avoid doing the work twice, not to watch people.** The user first, then by name. Never a ranking, score, percentage, comparison or "last seen".
  - **Counted for a person:** calls, emails and LinkedIn messages they made, meetings, and notes. Not import notes, automatic replies, emails that came back, or what customers did. LinkedIn is shown only when there is any.
  - **"Latest from the team"** also has what customers did ("Odette called Ana") and what people did who left. Only who, what, with whom and when: never the words or a subject, so replies stay private.
  - Customers = companies, and people without one, that they are in charge of.
- **`GET /tasks?assignedTo={id}`** is behind `/team/{id}/tasks`, the open tasks of one person.

### 1.30 Decisions made while building (batch 10D — the public demo)
- **Packages:** none added. Version 0.10.0. How to put the demo on a server: `docs/DEPLOY.md`, step 12.
- **Migration `AddDemo`:** `Accounts.EndsUtc` (empty = never ends; every existing account), `Accounts.HasSampleData` (false) and the table `DemoMarks` (at most one row). No existing row changes its meaning.
- **`Demo__Enabled`** is the only switch (`DemoMode`). Without it no endpoint, page, rate limit or background work of the demo exists. `[OnlyInDemo]` and `[NotInDemo("why")]` on a request are checked by `DemoGuardBehavior` (404, and 409 `not_in_demo`).
- **The mark** (`Infrastructure/Demo/DemoDatabase`): set at the first start, only when there is no account, under a table lock. A database with accounts and no mark is refused by the demo; a marked one is refused by the normal app. The app does not start and says why in `logs/start-problem.txt`. If the database gives no answer at the start, it is asked again later, and until then the API of the demo answers 503.
- **Really deleting accounts happens in one place, `DemoCleanup`,** the only exception to "no hard delete of user content". The statement that picks an account asks for its passed end date and for the mark; the demo mode is asked before. Never add another way.
  - One account = one transaction, with `FOR UPDATE SKIP LOCKED`, so two at once share the work. At start, every hour, and when a demo is started.
  - **A new table goes into `DemoCleanup.Steps`,** or `DemoCleanupTests` fails.
- **An ended account** is refused in `UserAccessReader`, at sign-in, at refresh and for its links, whether or not it is deleted yet. 401 `auth.demo_ended`. The refresh asks this before it changes the token, so every tab hears the reason. In the demo it also says so for a token it doesn't know: that account is gone.
- **In the browser** `bd-demo` in `localStorage` remembers the last account: when it ends, whether one can sign in again, and that it is over. So "This demo is over" also shows once the account is gone.
- **Endpoints:** `POST /demo/look-around` and `/demo/register`, anonymous, with the CSRF header and the Origin check. The normal registration is closed (404). The browser's time zone becomes the account's, so "this morning" is the visitor's.
- **The story** is data: `SeedData/demo-story.json`, days counted back from today, times never in the future. `demo-ai.json` has the three examples and the drafts. Sam, Ana and Ben have no password, and nobody can make a link for one.
- **Limits:** lifetimes and rows per account in `Domain/Common/DemoLimits`, checked by `DemoRowLimits` when saving (409 `demo_limit`). Deleted rows count too, because they still take room. `Demo__MaxAccounts` (500), `Demo__LookAroundPerHour` and `Demo__RegisterPerHour` (20 each, per visitor address). Full = 409 `demo_full`.
- **Nothing leaves the server:** `PretendMailClient`, `DemoMailVault` and `PreparedModelClient` are registered INSTEAD of the real ones, and `ReplyCheckService` is not registered. Everybody has a pretend mailbox. `DemoConnectionTests` listens to every connection the app opens. `publish.ps1` leaves `Anthropic__*` and `DataProtection__*` out of the demo's `web.config`.
- **What a shared link shows** is put into the HTML by `API/Hosting/DemoPage`: title, description, picture, complete addresses, and the numbers for the browser (`<meta name="bd-demo">`). It also corrects the fingerprint of `index.html` in `ngsw.json`. Everything but `/` gets `X-Robots-Tag: noindex, nofollow`.
- **The browser knows that it is the demo** from that tag, at once, without a request (`DemoService.isOn`). `ng serve` therefore has no demo.
- **The thin line** (`shared/demo-line.ts`) takes its own room: its height is in `--demo-line`, and whatever sticks to the top starts under it.
- **Pictures** in `public/demo` come from `tools/e2e.ps1 -Demo -Pictures`. Make them again after a change of Today or the story, and correct the picture's text on the first page.
- **`tools/e2e.ps1 -Demo`** publishes for real and tests that folder in Production as the demo. Not part of the normal run. The "full" test runs last and alone. In a test, an ended account may already be deleted by the visitor of another test.
- The link to the demo is in the README since batch 10F.

### 1.31 Decisions made while building (batch 10E — starting is simple)
- **Packages:** none added. **No migration.** Version 0.10.1. This changes the earlier decision that the app never touches its tables.
- **`DatabasePreparation`** (Infrastructure/Persistence) runs at the start, before anything else uses the database, and is asked through `DatabaseTables`. It creates a missing database, looks, and only then updates. If the database gives no answer at the start, the same happens with the first request that finds it.
- **One transaction for all missing steps,** behind an advisory lock. So a failed step undoes everything, the version before still works, and a second start waits and then finds nothing to do. **Every migration must therefore run inside a transaction:** no `suppressTransaction`, no `CREATE INDEX CONCURRENTLY`. `DatabaseUpdateTests` runs from every earlier migration with rows in it.
- **Checked before any change, and again inside the lock:** the mark of the demo and accounts (§1.30), and another program. Another program = none of our steps, but tables, views or a list of steps of somebody else in the schema where ours would go, or in any other schema when this same user owns them. What belongs to an extension, or to other owners in other schemas (hosted databases have those), doesn't count.
- **Refused = the app does not start** and says why in `logs/start-problem.txt` (in Development on the screen, without the places in the code). Texts never name the database, the user or the server (one exception: §1.32); a failed step is named with its SQLSTATE, never with the message of PostgreSQL. Found only after the start: 503 `database_wrong_kind` or `database_update_failed`, and the same file.
- **A lost connection or a deadlock** during an update is no failure: all was undone, and it is tried again after 5 seconds.
- **A database with steps this version doesn't know is never changed.** All ours there too: it works, with a line in the log. One missing: 503 `database_outdated`, as before.
- **`Database__UpdateAtStart`** (true) turns creating and updating off. The checks stay.
- **`startupTimeLimit="600"`** in `web.config`, because IIS otherwise ends a start after 2 minutes.
- **`tools/dev.ps1`** is the only command, also on the first day.
  - Without `launchSettings.json` and without its copy it asks for the PostgreSQL password, tries it, and makes both files, a signing key and `%USERPROFILE%\BragaDesk-keys` (`New-LaunchSettings`).
  - Before the app starts it compares the names of the files in `Migrations` with the database, by `psql`. Something is missing and there is an account: `backup.ps1` first. No backup, or no answer: nothing is started. It looks at the database of the `https` profile, the one it starts.
- **`tools/publish.ps1`** asks once and keeps the answers in `%USERPROFILE%\BragaDesk-server-settings.json`, or `BragaDesk-demo-settings.json` with `-Demo`. It never overwrites them. It checks the connection string every time (`Get-ConnectionProblem`, which never quotes it). For the demo it refuses a database called `bragadesk`, and localhost unless the file came with `-Settings` (a server may run PostgreSQL itself; `e2e.ps1 -Demo` does). At the end only what to do next, in three lines at most.
- **Tests of these scripts** run them unchanged in a copied folder with a user folder of its own, and stand-ins for `dotnet` and `npm` (`ScriptLab`). They never see the real `launchSettings.json`.
- **Heavy tests** (whole scripts, many databases) share one xUnit collection, "One at a time: much work for the computer". Running side by side they slowed the speed tests past their limit. A new heavy test goes in there too.
- **`e2e.ps1`** gives the app an empty database, in all three ways.

### 1.32 Decisions made while building (batch 10F — small fixes before the launch)
- **Packages:** none added. **No migration.** Version 0.10.2.
- **The demo is at bragadesk.com.** The README links to it near the top, and says that its time limits don't exist in one's own copy. The hosting company is still never named (§1.29).
- **Names of databases:** `BragaDesk_Demo` and `bragaDesk_demo` are two names for PostgreSQL. Before `DatabasePreparation` creates a database it looks for one that differs only in capital letters. If there is one: nothing is created, the app does not start, and it asks "There is already a database called "…". Did you mean that one?"
  - **The one text that names a database** (exception to §1.31): without the name nobody could answer. It is only in `logs/start-problem.txt`, the log and the screen of a developer. A visitor gets the usual 503 without it.
  - A user who may not create databases gets this question too. One who may not see the list of names is not asked, and all goes on as before.
  - With `Database__UpdateAtStart=false` nothing is created, so nothing is asked.
- **Files of Visual Studio for publishing** (`*.pubxml`, `*.pubxml.user`, `*.PublishSettings`) are ignored in every folder. `public-check.ps1` fails when git tracks one. It now looks for forbidden files by name in everything git tracks, also when the file was deleted on the disk. Its test uses a git repository of its own in the temporary folder.
- **The demo on a Monday:** Sam, Ana and Ben each make one call and send one email this morning, so the weekly line never starts at 0 touches. **They are only with companies whose place on Today they don't change.** `DemoWeekTests` holds the lists of Today, "Mine" and "Everybody", as they were before; a change of the story must keep them, or change them on purpose.
  - Before the morning of the story is over, all of today's entries are squeezed into the last 40 minutes, in the same order; just after midnight, into the minutes since midnight (`DemoStory.Moment`). A text of the story never names a weekday for something that happens today.
- **`www`** is redirected to the main address by Cloudflare (`docs/DEPLOY.md`, step 6), not by the app: the app accepts only `Client__Origin`.

### 1.33 Decisions made while building (batch 11 — nearest first, Check mail)
- **Packages:** none added. Version 0.11.0.
- **Migration `AddNearestFirst`:** `Companies.ZipCode` (null), `Accounts.StartingPlace` (null), `Accounts.NewContactsNearestFirst` (false). No existing row is changed.
- **Where the positions come from:** the 2026 Gazetteer files of the US Census Bureau (places, and ZIP Code Tabulation Areas), made into `Infrastructure/SeedData/us-places.txt` and `us-zip-codes.txt` by `tools/places.ps1`. **Never write a position by hand, and never ask an online service.** Another year: run the script with `-Year`, then the tests, and correct the year in `THIRD-PARTY-NOTICES.md`.
- **The distance is never stored.** It is worked out on every reading (`Repositories/Distances`), from the ZIP code, else city and state. So existing companies have it at once, and a change of place needs no update. A list reads the places of the filtered companies in one query and sorts them in memory; the page itself is read by id.
- **Rules, pure, in `Domain/Places`:** `PlaceNames` (Mt = Mount, St = Saint, Ft = Fort, capitals, dots, "NC" = "North Carolina"), `ZipCodes` (ZIP+4; zeros that Excel dropped come back in the import), `PlaceIndex`, `GeoPoint` (straight line, whole miles).
- **Never guessed:** no state, or a city that isn't found = no distance. Two places with one name in one state: when they are within 10 miles, the larger; otherwise none, and a ZIP code settles it. A ZIP code that isn't on the list falls back to city and state. When ZIP code and city disagree, the ZIP code counts.
- **Known limits:** a ZIP code only for post boxes is often not on the list, nor are places that aren't "places" for the Census (some towns in New England). The distance is between the middles of the areas; 0 is shown as "in the same area".
- **API:** `sortBy=nearest` and `withoutPlace=true` on `GET /companies` and `/people`; `distanceMiles` on both; `withoutDistance` in the page, only with that order and a starting place that is found. Without one the order is by name. `startingPlace` that isn't found is 422 on that field. Not in the order for deals or activity.
- **Today:** `CompanyFact.DistanceMiles` is a fact given to the engine, used only by `TodayEngine.NearestFirst` for the new people. Nothing else on Today reads it.
- **ZIP code, distance and starting place are never sent to the AI and never go into an email** (tests look for them). A confirmed capture keeps the ZIP code of the company.
- **The suggestion in Settings** is the ZIP code at the end of the postal address (`zipIn`). It only fills in the field.
- **The demo** starts from Anytown; its four invented towns have invented positions in `demo-story.json`, known only in demo mode.
- **"Check mail"** (`shared/check-mail.ts`, `ReplyService.checkMail`) says everything in one message: "2 new replies", "Nothing new" or the problem. "2 new replies" opens them one after the other in the window over the page, so nothing typed is lost. An opt-out keeps a message of its own, because it has "Undo".
- **Tests of distances** use the tables of the U.S. Coast and Geodetic Survey (Special Publication 238, 1947). The order "nearest" is in `ListSpeedTests` with 2,000 companies.
- **Bug fixed — a card that came back:** "Three things to try" and "Getting started" were shown again when the page was reloaded right after closing them, because the reload cut the request off. It is sent with `keepalive` now, like the refresh.
- **Bug fixed — "Email sent" and an empty timeline:** after a reload in the middle of sending, the page could have read its timeline just before the email was in it, and didn't read it again. It does now (`EmailService.resume`).
- **`public-check.ps1`** skips the private names only in lines of the two Census files that have exactly their form.

### 1.34 Decisions made while building (batch 12 — "No reply needed")
- **Packages:** none added. Version 0.12.0.
- **Migration `AddNoReplyNeeded`:** `Activities.NoReplyNeededUtc` and `NoReplyNeededByUserId`, both empty. No existing row is changed.
- **What it is:** the user says that what they told us needs no answer. It sends nothing and is no contact, no try, no touch and no answer. It takes away the reason "They replied" and nothing else: tasks, deals and a failing address stay.
- **What it covers:** the messages of that company or person that still wait, up to the last one the user was shown (`TodayReasonLine.LastMessageId`), in the order they were **written down**. So one that came while the page was open still shows. A message already answered is never marked.
- **No false "No reply in X days":** when their message is the latest contact and none waits, `TodayEngine.ForContact` gives no reason at all. After a later outbound contact the normal rules count.
- **For the whole account,** by any member, like an answer. Presses wait for each other (`WaitForTurnAsync`).
- **Undo** gives back exactly the messages of that press: the same moment, the same company or person, the same user. Pressing twice answers with the same moment, so Undo works in both windows. What a teammate marked first is theirs: nothing is changed and there is no Undo.
- **Endpoints:** `POST /today/no-reply-needed` and `POST /today/undo-no-reply-needed`. `ReplyDto.waits` says whether the message in the window still waits, and for whom. No more queries for Today.
- **In the window with the message** Undo and "Add a task" stay in the window: a notice behind a window can't be reached.
- **"Got it" is something else:** it only takes a message out of "New messages" and changes nothing on Today. Never use one text for the other.
- **"Add a task" opens anywhere** through `TaskFormService`; the form is in the shell. A notice can have two buttons (`more`), and then it stays 20 seconds.
- **The focus** goes to the item that takes the place of the one that left, and after Undo to the one that came back.
- **Bug fixed — a long company name** made the window with the message scroll sideways on a phone ("Open {company}").

---

## 2. Stack (canonical — don't substitute)

| Area | Choice |
|---|---|
| Backend | **.NET 10 (current LTS)**, ASP.NET Core Web API |
| Architecture | Clean Architecture + CQRS with **MediatR 12.x** (never 13+) |
| Validation | FluentValidation, run by a MediatR pipeline behavior |
| Mapping | **By hand** (static `ToDto()` / projections). No AutoMapper. |
| Data | EF Core + Npgsql, PostgreSQL (**local PostgreSQL 18** for now; Supabase only if/when deployed) |
| Auth | ASP.NET Core Identity + JWT Bearer (email login, no username). No Auth0, no Supabase Auth. |
| Frontend | Angular PWA (latest) — standalone components, **signals**, hand-rolled SCSS, CSS variables, four-theme system. No Angular Material / PrimeNG / Bootstrap. |
| AI | Anthropic Claude API behind `IStructuredModelClient`; **model name in config**, never in code |
| Background jobs | `BackgroundService` (IHostedService) |
| Dev HTTPS | mkcert (Angular), `dotnet dev-certs` (API) |
| Tests | xUnit, NetArchTest.Rules, WebApplicationFactory, Vitest (PWA) |

### Versioning policy
1. **.NET:** current LTS (10). Move to the next LTS within ~6 months of its release; skip STS.
2. **Microsoft packages** (EF Core, Identity, JwtBearer, Npgsql EF provider): same major as .NET.
3. **Everything else:** latest stable at project start.
4. **Pins exist only for licensing:** **MediatR 12.x** — use the latest 12.x that is Apache-2.0; never 13+. Before adding any package, check its license is free for commercial use.
5. Upgrade pass twice a year: bump versions, run all tests, change nothing else in that pass.

---

## 3. Repository layout

```
BragaDesk/
├── src/
│   ├── BragaDesk.API             # Controllers (thin), Middleware/ConfigurationMiddleware.cs, BackgroundServices/, Program.cs
│   ├── BragaDesk.Application     # Features/{Feature}/Commands|Queries, Interfaces/, Behaviors/, Common/
│   ├── BragaDesk.Domain          # Entities/, Enums/, Today engine rules (pure)
│   ├── BragaDesk.Infrastructure  # Persistence/ (DbContext, factory, Configurations/, Migrations/), Services/, Options/
│   └── BragaDesk.PWA             # Angular
├── tests/
│   ├── BragaDesk.ArchitectureTests
│   ├── BragaDesk.UnitTests
│   ├── BragaDesk.IntegrationTests
│   ├── e2e/                      # Playwright + axe-core (own package.json, `npm run smoke`)
│   └── BragaDesk.TenantIsolationTests   # added in the hardening batch
├── seed/        # synthetic sample data only — never real data; ai/prices.json (the lists of the Census are in Infrastructure/SeedData)
├── tools/       # dev.ps1 (start everything, also the first time), e2e.ps1, backup.ps1, import.ps1, ef.ps1 (make migrations), ai-check.ps1 (+ ai-check/), public-check.ps1,
│                # publish.ps1 (+ server/), migration-script.ps1, reset-password.ps1 (+ reset-password/), places.ps1 (lists of cities and ZIP codes)
├── publish/     # made by publish.ps1 and migration-script.ps1; may hold passwords (git-ignored)
├── ssl/         # local https certificate, created by the scripts (git-ignored)
├── docs/        # SETUP.md (short), DEPLOY.md (a server), server-settings.example.json, images/ (README pictures, made by tools/e2e.ps1 -Pictures)
├── Directory.Build.props     # author, copyright and version of the .NET projects
├── LICENSE.md, THIRD-PARTY-NOTICES.md
├── CONTRIBUTING.md  # very short: pull requests are closed for now, where bugs and ideas go
├── README.md    # for somebody who has never seen the project; its title is written by scripts/apply-app-name.mjs
├── CLAUDE.md
├── AGENTS.md    # one line: "See CLAUDE.md for project rules, architecture, and conventions."
└── BragaDesk solution file
```

---

## 4. Layering rules (enforced by architecture tests)

- Dependencies point inward: API → Application → Domain. Infrastructure → Application + Domain.
- **Domain depends on nothing** (no EF, no MediatR, no ASP.NET).
- **Application never references Infrastructure.** It defines interfaces; Infrastructure implements them.
- Composition root exception: `Program.cs` may reference Infrastructure for DI registration only.
- Service registration lives in `ConfigurationMiddleware.cs` extension methods (`SetupDatabase`, `SetupAuthentication`, `SetupCors`, `SetupMediator`, `SetupServices`…), not inline in `Program.cs`.
- Third-party SDKs (Anthropic, etc.) are referenced **only** by Infrastructure. External services are called from **handlers** through interfaces, never from controllers.

Architecture tests fail the build if:
- API references `DbContext` or EF types (except the composition root);
- Domain depends on Application, Infrastructure, MediatR or EF Core;
- Application depends on Infrastructure;
- a controller injects anything but `IMediator` (constructor, `[FromServices]` or a property);
- an external SDK appears outside Infrastructure;
- a `*Command` implements neither `IMutatingCommand` nor `IAllowedWhenReadOnly`.

---

## 5. CQRS — strict

- **Controllers are thin (≈3 lines):** build the Command/Query → `await _mediator.Send(...)` → return the result. Only `IMediator` is injected. No `DbContext`, LINQ, business logic, mapping or external calls in controllers.
- Every read is a Query, every write is a Command. Handlers use **repository interfaces** (Application) implemented in Infrastructure.
- Return **DTOs**, never entities. Map by hand.
- **Business errors return `Result<T>`** (not found, not allowed, limit reached, validation). One helper turns a `Result` into the HTTP response (404 / 409 / 422 + ProblemDetails with a stable `code`). Bugs and infrastructure failures still throw and hit the global exception handler.
- **Validation:** FluentValidation validators next to their command; a pipeline behavior runs them.
- **Read-only guard:** write commands implement `IMutatingCommand`; a behavior blocks them when the account/member is read-only. Commands that must still work read-only implement `IAllowedWhenReadOnly`.
- **Lists are always paged:** `PagedResult<T>`, `?page=1&pageSize=25&search=&sortBy=&sortDescending=`, max 100 per page.
- **Reference slice:** `GetCompanies` (query → handler → repository → controller, with auth + account scoping). Every new feature copies it.

---

## 6. Domain conventions

- `BaseEntity`: `Id` (`Guid.CreateVersion7()`), `CreatedUtc`, `UpdatedUtc` — timestamps set by a `SaveChanges` interceptor.
- Opt-in interfaces: `IAccountOwned` (`AccountId`), `ISoftDeletable` (`IsDeleted`, `DeletedUtc`). Query filters applied by reflection over these interfaces.
- Entities: private setters, private parameterless ctor (EF), static `Create(...)` factory, named domain methods with guards.
- One `IEntityTypeConfiguration<T>` per entity, applied via `ApplyConfigurationsFromAssembly`.
- Data read as a whole and never queried piecemeal → **jsonb**.
- Soft delete on user content; `IgnoreQueryFilters()` only where explicitly needed (greppable, commented why).
- **All dates UTC.** `SaveChanges` normalizes every `DateTime` to `DateTimeKind.Utc`.
- Content is data, not code (default pipeline stages, follow-up defaults live as data/config, not scattered constants).
- **One source of truth for numbers** (limits, defaults) exposed via the API; never hard-coded in the UI.

---

## 7. Auth & security (v1 subset)

- Identity with **email as the only identifier**. Strong password policy.
- Access token: short-lived JWT (15 min), **in memory only** in the PWA.
- Refresh token: `HttpOnly`, `Secure`, `SameSite=Strict` cookie, path-scoped (`/api/v1/auth`), stored **hashed**, **rotated** on every use; reuse of a revoked token revokes all of the user's tokens. CSRF-protected refresh and logout endpoints (custom header `X-BD-CSRF: 1` + Origin check against `Client__Origin`).
- Lockout after 5 failed sign-ins (15 minutes); sign-in failures never reveal whether the email exists.
- **A token is not enough:** every request checks that its user is still active (§1.28), and the role that counts is the one in the database.
- JWT claims: `sub`, `email`, `accountId`, role. `MapInboundClaims = false`. Read claims only through `ClaimsPrincipal` helpers (`GetUserId()`, `GetAccountId()`).
- Rate limiting on login, register, refresh (built in batch 3), invite and reset links (batch 10B), AI (per user, batch 8) and mail endpoints (per user, batch 9A) (429 + `Retry-After`).
- Anonymous `GET /health` (DB connect check, no side effects).
- Global exception handler (`IExceptionHandler`): ProblemDetails, never a stack trace.
- **Never log** secrets, tokens, connection strings, email addresses, subjects, message text, text the user typed, or AI prompts and output. Log ids, status, codes (a mail server's reply code too, never its words) and counts. Exceptions go through `SafeException.Describe`.
- Never show raw provider errors (e.g. AI) to users; log details, show a friendly message.
- **Fail fast:** outside Development, refuse to start if a required setting is missing or a placeholder (log the setting name, never its value).
- Not built yet: 2FA, email confirmation, password-reset email, export & close-account.

---

## 8. Multi-tenancy (non-negotiable)

- Every owned row has `AccountId`. **The account always comes from the token**, never from the body or URL.
- Global query filters filter through a **property on the DbContext** (`CurrentAccountId => _ctx.AccountId`) — never capture the tenant as a constant.
- **Fails closed:** no account in the token → zero rows.
- Another account's record returns **404**.
- **Every id the client sends** (company, person, deal ids) is checked for ownership before use.
- Tenant isolation test suite (opt-in, real local DB, two accounts) is added in the hardening batch.

---

## 9. Optional modules used

### AI
- Calls go through `AiRunner` → `IStructuredModelClient` (interface in Application, implemented in Infrastructure). Model name from config. Tests fake the client, not the services. **Tools and tests never call the real API**; only `tools/ai-check.ps1` does, and the maintainer runs it.
- **Structured outputs with small, flat schemas** (schema-size guard test). Strict validation in our code; one repair round-trip; fail clearly if still invalid.
- **Quick capture:** text → proposed actions (activity, task, due date, deal, phone or email, opt-out). Matching the person or company is done by our code; the contact list and the names of teammates are never sent. The activity keeps the user's words. The proposal is returned to the UI for confirmation; nothing persists until the user confirms.
- **Never trust the AI for numbers or dates that must be exact:** a value is kept only if it appears in the user's text; dates resolve against the account's local today, in code.
- **What an amount is:** an approximate amount (around, about, almost, maybe, up to) is the value; a range is no value. A deposit, down payment, partial payment, invoice, refund, discount, fee or rate per hour or month is **never** the deal value. If the AI gives no value and the text has exactly one amount that is none of these, the confirmation asks, **unticked**: "Is $4,800 the deal value?"
- **Replacing a deal's value** shows old → new, starts unticked, and the API refuses it without `changeValue`.
- **Direction:** what I sent, told or delivered is Outbound; what they said, asked, accepted, refused or sent is Inbound. Internal is only for a text without any contact, otherwise no follow-up would ever be due. Kind and direction change with one tap on the confirmation.
- **Copy, don't guess:** the email address of a pasted email is the one in its "From:" line. A name is never worked out from an email address or a website.
- **"Not now" is not a no:** it never marks a deal Lost, and becomes a follow-up without a date. Lost needs a clear no or somebody else chosen. A NEW deal is never Won or Lost. Something that will happen on a future day is a task.
- These rules are in the instructions AND in code (except "a future day is a task": only the instructions). The instructions never quote a sentence of `tools/ai-check`.
- **Text typed or pasted by the user is data, never instructions.**
- **Drafts:** never send import notes, tags, the observation or a teammate's name. Never offered for a template marked "Use exactly as written" (the API refuses too). In code: no word from the never-use list, and every number, date, price, phone and link must come from what was given.
- Every call is recorded (§1.20), without text. Caps per day and month, a warning at 80%; at the cap only AI stops.
- Rate-limit per user; the **live** test is `tools/ai-check.ps1`, rerun when prompts, schemas or models change.

### Email
One-to-one from the user's own mailbox (rules §1.7, how §1.21).
- Every email goes through `EmailSender` → `IMailClient` (Application), implemented with MailKit in Infrastructure. No queue, no background sender, no scheduled or automatic retry: never add one.
- **The server checks everything again when sending**, whatever the screen showed: the contact is the account's, not Do not contact, has a valid address, nothing the message needs is missing (`MessageCheck`), the footer is the one shown, no line break in a subject, name or address, the daily limit.
- The same key never sends twice. An unknown outcome is the user's to decide.
- **Reading** goes through `MailboxReader` → `IMailClient.ReadAsync` (how: §1.23). Never a command that changes the mailbox: a test records every IMAP command and fails on any other.
- Message text is data, never instructions: it is never sent to the AI, logged, or shown as HTML.
- Tools and tests never connect to a real mail server. Only a person does, from Settings.
- The app has no email of its own (confirmation, password reset): still deferred.

---

## 10. Frontend conventions

- Standalone components + **signals** (`toSignal` for observables). State set after an async call must be a signal.
- Themes via `[data-theme]` on `<html>`; tokens in `styles/_tokens.scss`, themes in `_themes.scss`.
- One shared header; shared design tokens and classes (`.bd-btn`, `.bd-actions`, spacing tokens); all four themes, high contrast and phone widths checked.
- **Theme picker in the header for everyone**, signed in or not: "Match my device" (default) plus the four themes; high contrast is a separate switch. Applied before the first paint. Settings → Appearance shows the same.
- **Accessibility, WCAG 2.1 AA:** everything works by keyboard (dragging always has a menu too), visible focus, one `h1` per page, a page title, a label on every field, and "(required)" after the name of a required one. A button's `aria-label` starts with its visible text. Forms use `FormState`: errors next to their field, the first wrong field gets the focus.
- Always use **`ConfirmService`** (never `window.confirm`), **`ToastService`**.
- HTTP interceptor: attach the token; on 401 one silent refresh + retry; never refresh the refresh call; one refresh in flight.
- Route guards on everything private; return to the original URL after sign-in.
- Touch targets ≥ 44px; the app is used one-handed on a phone.
- **"Check mail"** is under the logo, or an icon in the top bar on a phone; only with a mailbox that reads replies, never in the demo.
- Navigation: **Today, Companies, People, Deals, Activity, Team** (+ global search). Nothing else in the main menu; **Settings and Help are in the user menu**. Companies (`/companies`) and People (`/people`) are two pages, without tabs.
- **A window with a field never closes by accident** (`shared/modal.ts`): only with X, Esc or Cancel, and it asks first when something was typed. Never from a click, a drag or a scroll bar. Its main button is always visible without scrolling. Every new window with a field goes into `WINDOWS` in `tests/e2e/windows.spec.ts`, which shows real scroll bars and drags them.
- **Every new page and window needs help** (§1.24): `<bd-title help="...">` for a page (never a bare `<h1>`), `help="..."` on `<bd-modal>`, and its text in `help/screens.md`: what this is for, what you can do here, one example. A word or a setting that isn't obvious gets `<bd-hint about="...">` and its text in `help/words.md`. A changed button name changes the help too. Tests fail otherwise.
- **Texts are for somebody who has never used a CRM:** short sentences, everyday words, and what happens when a button is pressed. An empty page says what will appear there and has a button for the first step.
- **A row of a list opens its record** (except its own buttons), and looks like it.

---

## 11. Config, secrets & infrastructure

- Local secrets/env vars in `src/BragaDesk.API/Properties/launchSettings.json` (`Section__Key` style). **Never in `appsettings.json`.** `launchSettings.json` is git-ignored and **must never be committed**; `launchSettings.example.json` next to it shows its shape with placeholders only (`docs/SETUP.md`). `BragaDesk.API.http` holds only obviously fake values. Bind to strongly-typed `Options` classes.
- `dotnet ef` doesn't read launchSettings → `tools/ef.ps1` reads the connection string from launchSettings, then runs `dotnet ef`. The design-time DbContext factory has **no fallback connection string** — it fails with a clear message.
- Local database: PostgreSQL 18 on the developer's machine, database `bragadesk`. The app creates it; `dev.ps1` writes the connection string the first time (§1.31).
- `DataProtection__KeysPath`: the folder of the keys that encrypt mailbox passwords, outside the repository (`docs/SETUP.md`).
- `.gitignore`: `ssl/`, `App_Data/`, `*.pfx`, `*.key`, `*.pem`, and any real data files (`*.xlsx` outside `seed/`, `data/`).

---

## 12. Testing standards

- All test projects must pass before work is called done.
- Integration tests: WebApplicationFactory on **local PostgreSQL** — never SQLite — with a throwaway `bd_test_{guid}` database per run (created, migrated with the real migrations, dropped at the end; details §1.15). Fakes for AI, an in-process server for mail; at least some go through real HTTP so authorization runs. Tests share the run database, so each test creates its own accounts and only asserts on those accounts' rows.
- **Speed tests must pass without database statistics**, the state right after a bulk load, and measure with them too. They use `Postgres/SpeedLab`: a `bd_test_` database of their own with autovacuum off, so no other test and no background job can collect statistics and hide a bad query. Never fix one by running `ANALYZE` first, raising the limit or skipping it. A new main list goes into `ListSpeedTests`.
- `SmokeTests` walks the whole API over HTTP (register → … → logout); it replaces the manual `.http` check.
- **Playwright** (`tests/e2e`; `npm run smoke` there or `tools/e2e.ps1`, with `-Grep` and `-Screenshots`; `-Published` for the published folder, `-Demo` for the public demo, §1.30): the real app and API against a throwaway `bd_test_` database, at desktop and phone size. A test fails on any console error or unexpected 4xx/5xx. Prints what failed and one summary line; the report is `tests/e2e/report/index.html` (git-ignored).
- **Every new screen goes into `tests/e2e/screens.ts`**: it is then checked with axe-core (no serious or critical issue), contrast, 44 px targets and labels in every theme and in high contrast, for sideways scrolling at 320, 390, 900 and 1280 px, and photographed by `-Screenshots`. Tests marked `@desktop` run once, not per device.
- If PostgreSQL is not reachable, integration tests fail with one clear message; they are never skipped.
- **A test must be able to fail:** for important fixes, temporarily break the fix by editing the file, confirm the test fails, restore it.
- The Today engine is tested as pure functions with fixed "now" values.
- Report honestly what was **not** verified.

---

## 13. Working agreement for AI coding tools

- Read this file in full before writing code. If a request conflicts with it, **stop and flag it**. Record new decisions here. Update this file after major features.
- **The `bragadesk` database holds real data. Tools, tests and manual checks never connect to it**: they use throwaway `bd_test_` databases only. The exceptions are the scripts a person runs (`dev.ps1`, `import.ps1`, `backup.ps1`, `ef.ps1`).
- **NEVER delete, move, rename or overwrite `src/BragaDesk.API/Properties/launchSettings.json`.** It is not in git, so it can't be brought back. Tests of anything that touches it use a folder of their own.
- **Never commit, merge, push or deploy.** The maintainer handles git. Never run `git checkout`, `git restore`, `git reset` or `git stash`. Read-only git (`status`, `diff`, `log`) is fine.
- Don't add packages without asking (unless the prompt lists them), and check licenses. A package that ships goes into `THIRD-PARTY-NOTICES.md`.
- **Ask before assuming anything about the setup** (machine, database, accounts).
- Create migrations, but **don't apply them** unless asked. The app applies them when it starts, so never start it with the real `launchSettings.json`: that would change the `bragadesk` database.
- Never print connection strings, keys or tokens.
- Keep to the prompt's scope: don't build deferred features "while you're there."

---

## 14. Never do

❌ Auth0 / Supabase Auth · ❌ MediatR 13+ · ❌ AutoMapper · ❌ Angular Material / PrimeNG / Bootstrap · ❌ `window.confirm()` · ❌ raw errors or stack traces to the client · ❌ hard delete of user content (only `DemoCleanup`, §1.30) · ❌ secrets in `appsettings.json` · ❌ logic, queries or external calls in controllers · ❌ tenant id from the request · ❌ scattered hand-written `WHERE AccountId` · ❌ hard-coded limits/defaults in the UI · ❌ AI model name in code · ❌ AI-invented numbers · ❌ saving AI output without user confirmation · ❌ sending an email nobody pressed Send for (no schedule, no bulk, no automatic retry) · ❌ showing, returning or logging a mailbox password · ❌ committing real data, real names or anything private (`tools/public-check.ps1`)

---

## 15. Build order

See §1.10. One batch per session; Each batch is tested by hand before the next one.
