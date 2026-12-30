# BragaDesk

A simple customer manager for a small business. It runs on your own Windows computer and opens in your browser.

Most tools for this show you lists. This one opens on **Today**: a short list of who needs you now, the most important first. After a call, an email or a visit you write down in a few words what happened, and the app remembers it: who it was, what to do next, and when to try again if nobody answers.

**Try it:** [bragadesk.com](https://bragadesk.com). Press "Look around", no account needed. It uses invented data, and everything is deleted after 24 hours, or after 7 days if you create an account.

![Today: what to do first, and what comes after it](docs/images/today.png)

What it does:

- **Companies and people**: your address book, with everything that ever happened with each of them.
- **What happened?**: write one sentence after a call or a visit. With the AI turned on, it fills in the call, the task and the date, and you check it before it is saved.
- **Email from your own mailbox**: one email to one person, only when you press Send. Replies show up in the app.
- **Reminders**: whoever did not answer comes back to Today after a few days.
- **Nearest first**: say where you start from, and your lists show who is closest. The app works this out by itself, without any online map.
- **Deals**: the jobs you hope to win, from "New" to "Won".
- **A team, if you have one**: everybody sees who did what and who takes care of which customer. The app asks before two of you contact the same one.
- **Import**: bring in the list you already have in Excel, with your own column names.
- **Help** on every page and in every window, for people who have never used a tool like this.

| | |
|---|---|
| ![The list of companies](docs/images/companies.png) | ![One company, with what to do and what happened](docs/images/company.png) |
| ![The deals, in columns from New to Won](docs/images/deals.png) | ![Writing an email to one person](docs/images/write-message.png) |

Everything in these pictures is made up.

## Built with

- **.NET 10** and ASP.NET Core, in **Clean Architecture**: the rules of the business know nothing about the web or the database.
- **CQRS** with MediatR: every action is one command, and every question is one query.
- **PostgreSQL**, multi-tenant: many businesses in one database, and each sees only its own data.
- **Angular PWA**: runs in the browser, on a computer or a phone.
- **Optional AI**: it proposes and never decides. Nothing is saved until you say yes.
- **Automated tests**: about 1,900 for the server part, about 100 for the browser app, and about 440 that use the whole app in a real browser, on desktop and phone size.

```
Angular PWA  ──►  ASP.NET Core API  ──►  Commands and queries  ──►  Business rules
                                                  │
                                                  ▼
                              PostgreSQL  ·  your mailbox  ·  AI (optional)
```

More in [For engineers: how it is built](#for-engineers-how-it-is-built).

It is free, with the full source code. Created by [Luis Bragagnolo](https://luisbragagnolo.com), Software Engineer & Cloud Architect. See [License](#license).

## Contents

1. [What you need to install](#what-you-need-to-install)
2. [Setup, step by step](#setup-step-by-step)
3. [Every setting explained](#every-setting-explained)
4. [The first time you open it](#the-first-time-you-open-it)
5. [Working as a team](#working-as-a-team)
6. [Connecting your mailbox](#connecting-your-mailbox)
7. [Turning on the AI](#turning-on-the-ai)
8. [Importing a list](#importing-a-list)
9. [Backing up and restoring](#backing-up-and-restoring)
10. [Updating](#updating)
11. [Running the tests](#running-the-tests)
12. [Common problems](#common-problems)
13. [For engineers: how it is built](#for-engineers-how-it-is-built)
14. [Bugs and ideas](#bugs-and-ideas)
14. [License](#license)

## What you need to install

You need Windows 10 or 11, about 3 GB of free space, and these programs. Install them with their normal installers.

| Program | Version | Where to get it | What it is for |
|---|---|---|---|
| .NET SDK | 10.0.4xx, at least 10.0.405 | <https://dotnet.microsoft.com/download/dotnet/10.0> | Runs the server part. It brings the ASP.NET Core runtime, which must be 10.0.16 or newer. |
| Node.js | 24 (LTS) | <https://nodejs.org> | Runs the part you see in the browser. |
| PostgreSQL | 18 | <https://www.postgresql.org/download/windows/> | The database. The installer asks you to choose a password: **write it down**, you need it below. Keep the port 5432. |
| Git | any | <https://git-scm.com> | Only if you get the project with Git. |
| mkcert | any | <https://github.com/FiloSottile/mkcert> | Optional. Makes the certificate for the browser. Without it, the certificate of .NET is used. |

Then open **PowerShell** (press the Windows key, type `powershell`, press Enter) and check:

```powershell
dotnet --list-sdks
dotnet --list-runtimes
node --version
```

You should see an SDK that starts with `10.0.4`, a line `Microsoft.AspNetCore.App 10.0.16` or higher, and `v24` or higher. If a command is not found, close PowerShell, open it again, and try once more.

## Setup, step by step

All commands are typed in PowerShell, in the folder of the project.

### 1. Get the project

Clone it with Git, or download it as a ZIP file and unpack it. Use a short path without spaces, for example `C:\Projects\customer-desk`. Go into that folder:

```powershell
cd C:\Projects\customer-desk
```

### 2. Allow the scripts of the project

Windows does not run PowerShell scripts until you allow it. This allows them for your user only:

```powershell
Set-ExecutionPolicy -Scope CurrentUser RemoteSigned
```

If you downloaded a ZIP file, also run this, because Windows blocks downloaded scripts:

```powershell
Get-ChildItem .\tools -Recurse -Filter *.ps1 | Unblock-File
```

### 3. Start it

```powershell
.\tools\dev.ps1
```

The first time it asks for one thing: **the password you chose when you installed PostgreSQL**. Then it does the rest by itself: it writes your settings, creates the database, and downloads what the app needs. This takes a few minutes. Windows may ask you to trust a certificate for this computer: say yes. When it says `Ready`, your browser opens <https://localhost:4200>.

The demo's time limits don't exist in your own copy. Your data stays until you delete it.

Leave the PowerShell window open while you use the app. Press **Ctrl+C** in it to stop everything. From now on, this is the only command you need each day.

> Your settings are in `launchSettings.json`. The file holds your password, so it never goes into Git. `dev.ps1` says where it is, and keeps a copy in your user folder: `BragaDesk-launchSettings-copy.json`. If the file ever goes missing, it is put back from there. When you change a setting, change it in the copy too.

## Every setting explained

You don't have to change any of them to use the app: `dev.ps1` filled in what is needed.

They are all in `src\BragaDesk.API\Properties\launchSettings.json`. The file has two parts, `http` and `https`, with the same settings. **Change both in the same way.** Then stop the app and start it again.

### The ones in the example file

| Setting | What it is | Required? | Where to get it |
|---|---|---|---|
| `ConnectionStrings__DefaultConnection` | How to reach the database: computer, port, name, user and password. | Yes | From your PostgreSQL installation. The older name `ConnectionStrings__Default` still works when this one is missing. |
| `Jwt__Issuer` | A name for who gives out the sign-in passes. | Yes | Make one up. |
| `Jwt__Audience` | A name for who the passes are for. | Yes | Make one up. It may be the same as the one above. |
| `Jwt__SigningKey` | The secret that proves a pass is real. | Yes | `dev.ps1` makes one. Any random text of 32 characters or more. If you change it, everybody has to sign in again. |
| `Client__Origin` | The address you open in the browser. | Yes | `https://localhost:4200`. Another port here also changes where the app starts. |
| `Auth__AllowRegistration` | May new users create an account of their own? | No (no) | `true` for the first start. You may set it to `false` after you made your account. Invites to your team work either way. |
| `DataProtection__KeysPath` | The folder with the keys that lock your mailbox password. | Only to connect a mailbox | A full path **outside** the project. In this file every `\` is written twice. `dev.ps1` chooses `BragaDesk-keys` in your user folder. |
| `Anthropic__ApiKey` | Your key for the AI. | Only for the AI | <https://console.anthropic.com>, under API keys. It costs money for each use. |
| `Anthropic__CaptureModel` | The AI model that reads what you write in "What happened?". | With the key | Leave it as in the example. |
| `Anthropic__DraftModel` | The AI model that writes drafts of messages. | With the key | Leave it as in the example. |
| `ASPNETCORE_ENVIRONMENT` | Says that this is a personal computer, not a public server. | Yes | `Development`. |
| `applicationUrl` | The addresses of the server part. | Yes | Leave them, unless a port is taken by another program. |

### More settings, only if you need them

These are not in the example file, because the app has a value for each of them. To change one, add a line next to the others.

| Setting | What it is | Normal value |
|---|---|---|
| `Jwt__AccessTokenMinutes` | Minutes until the app renews your sign-in in the background. | 15 |
| `Auth__RefreshTokenDays` | Days until you have to sign in again when you don't use the app. | 14 |
| `Anthropic__TimeoutSeconds` | How long to wait for an answer of the AI. | 40 |
| `RateLimiting__CredentialsPermitLimit` | Tries to sign in or register, per computer. | 10 in each window |
| `RateLimiting__RefreshPermitLimit` | Renewals of the sign-in, per computer. | 30 in each window |
| `RateLimiting__AiPermitLimit` | Uses of the AI, per user. | 15 in each window |
| `RateLimiting__MailPermitLimit` | Emails and mailbox tests, per user. | 20 in each window |
| `Database__MaxConnections` | The most connections to the database at once. | 100, and 10 on a server |
| `Database__UpdateAtStart` | `true`: the app creates its database and updates its tables when it starts. `false`: you do it yourself, with the file of `.\tools\migration-script.ps1`. | `true` |
| `RateLimiting__WindowSeconds` | How long such a window is, in seconds. | 60 |
| `Dev__FakeAi`, `Dev__FakeMail` | For tests only: `true` answers with a made-up AI or mail server. Nothing is really sent. | `false` |

A server that others can reach needs a few more: [docs/DEPLOY.md](docs/DEPLOY.md).

Everything about your work, such as how many days until a follow-up or how much the AI may cost, is in the app, under **Settings**.

## The first time you open it

1. Press **Create an account**. Write your name, the name of your business, your email and a password of at least 12 characters.
2. Five short cards show you around. You can skip them.
3. Follow the list **Getting started** on Today: your address, your mailbox, your first email template, your first company, and your first contact. Each step is ticked by itself when it is done.

A **?** next to every title explains the page you are on. The whole help, with a search, is in the menu behind the little person at the top right.

Would you like to look around with invented data first? Import the sample list, as shown in [Importing a list](#importing-a-list).

## Working as a team

**Everybody must be able to reach the same server.** Set up as on this page, the app runs only on your own computer, and there it works for one person. An invite link you make there opens only on that computer. To work as a team, put the app on a server: [docs/DEPLOY.md](docs/DEPLOY.md) shows how, step by step.

Whoever creates the account is its first **manager**. Everybody else is a **member**, or a manager too.

| | Member | Manager |
|---|---|---|
| See and work with all customers, deals, tasks and history | Yes | Yes |
| Change their own name, password and mailbox | Yes | Yes |
| Change the message templates | Yes | Yes |
| Delete notes, calls and tasks | Only their own | Yes |
| Delete companies, people and deals | No | Yes |
| Import a list | No | Yes |
| Change the settings of the business and of the AI | No | Yes |
| Invite and remove people, change roles | No | Yes |

**What everybody is doing:** the page **Team** in the menu has a card for each person: what they did in the last 7 days, the last thing they did and with whom, their customers and their open tasks. Below are the latest things from the whole team. It is there so that nobody does the same work twice.

**To invite somebody:** open **Team** in the menu and press **Invite somebody**. You get a link. Copy it, or open it in your email app, and give it to that person. The app sends nothing by itself. They write their name, choose a password, and are in. The link works once, for 7 days.

**When somebody leaves:** press **Change** next to their name, then **Remove from the team**. The app asks who gets their customers and open tasks. They are out at once. What they did stays, with their name. You can bring them back later.

**When somebody forgot their password:** press **Change**, then **Link for a new password**. The link works once, for 24 hours. This is for members only. For the only manager there is a script, see [Common problems](#common-problems).

What a customer answers is private: your team sees that a reply came, and only you can read it.

## Connecting your mailbox

You can use the app without this. Then your messages open in your own email program, and you send them there.

1. Check that `DataProtection__KeysPath` is set (see above).
2. In the app, open **Settings** and fill in your **Postal address**. It goes under every email, and without it none is sent. Press **Save account**.
3. Go to **Email**, write your email address and press **Suggest servers**. If nothing is filled in, look on the website of your mail provider for "SMTP" (outgoing) and "IMAP" (incoming).
4. Write the password. Gmail, Yahoo, iCloud and others want an **app password**: a second password that you make on their website, in the part about security. Your normal password will not work there.
5. Press **Save and test**. It says what works and what doesn't.
6. Press **Send me a test email**.

Good to know:

- The app sends an email only when you press Send, to one person at a time.
- It looks for replies every few minutes. To look right away, press **Check mail**, under the logo. On a phone it is the two round arrows at the top.
- It reads your mailbox to find replies. It never deletes, moves or marks anything there. The only thing it adds is a copy of each email you send, in your Sent folder. You can turn that off.
- Your password is saved in a locked form. The keys only work for your Windows user on this computer.

## Turning on the AI

The AI is optional, and off at first.

1. Make an account at <https://console.anthropic.com>, add some money, and create an API key.
2. Put the key after `Anthropic__ApiKey` in `launchSettings.json`, in both parts. Stop the app and start it again.
3. In the app, open **Settings**, go to **AI**, tick **Use AI** and press **Save AI settings**.

There you also choose the most it may cost in a day and in a month. When that is reached, only the AI stops.

What you write in "What happened?" is sent to Anthropic. So is what a draft needs: your template, the first name, the name of the company, and your last notes about them. Your list of customers and the replies people sent you are never sent. Neither are ZIP codes, distances, and where you start from.

## Importing a list

You can bring in companies and people from Excel (`.xlsx`) or a `.csv` file. In a team, only a manager can.

### In the app

1. Open **Companies** and press **Import**.
2. Choose your files, or drop them on the page. No list at hand? Press **Download an example file**: its companies are invented.
3. Look at each column of your list and what it becomes in the app. The names can be your own, such as "Customer" or "Mobile": the app suggests a match, and you change what is wrong. Only the name of the company is required.
4. If you like, write a tag. Every company of the file gets it, so that you find them again.
5. Press **Check the list**. You see what would be added, what is skipped, and why. Nothing is saved yet.
6. Press **Import**, and then **See the new companies**.

Rows with errors are left out. Download them as a `.csv`, fix them in Excel, and import that file.

Good to know:

- Companies you already have are skipped, and nothing you wrote is changed. So you can import the same file twice. A company you deleted does not come back.
- Each file is saved completely or not at all.
- A column with ZIP codes is imported too. With it, or with a city and a state, the app can say how far away a company is.
- If the file has several sheets, you choose one. A sheet called `All` is suggested.
- At most 5 MB and 2,000 rows in a file.

### With a script

For many files at once, or when you do it often. It only knows the column names below. Leave the app running, open a **second** PowerShell window in the folder of the project, and try it with the invented sample:

```powershell
.\tools\import.ps1 -File .\seed\maple-county-prospects.xlsx -Tag "sample"
```

It asks for the email and password of your account, shows what it would do, and saves only after you answer `Y`. The tag is a word that every company of the list gets, so that you find them again.

The columns it knows:

- The first row has the names of the columns, in any order. Only `Company` is required.
- For the company: `Website`, `City`, `State`, `Industry`, `Email`, `Phone`, `Segment` (becomes a tag).
- For people: `Contact name` and `Contact role`, or `Person 1 Name`, `Person 1 Title`, `Person 1 LinkedIn URL`, and the same for persons 2 and 3.
- `Why contact`, `Approx size`, `Contact page URL`, `Source URL`, `People source URLs` and `Date added` go into a note.
- Other columns are ignored, and you are told which.
- If the file has a sheet called `All`, only that one is read. Otherwise the first one.

To import several files at once, use `-Folder`. It takes every file in that folder whose name ends in `-prospects.xlsx`.

## Backing up and restoring

### Back up

```powershell
.\tools\backup.ps1
```

This saves everything into one file in `Documents\BragaDesk-backups` and checks it. Do it every week, and copy the file to another place, such as a USB stick.

Also keep a copy of these two. They are not in the backup:

- `launchSettings.json`
- the folder in `DataProtection__KeysPath`

Without that folder you only have to write your mailbox password again. Nothing else is lost.

### Restore

Never restore over the database you use. Make a new, empty one, and put the backup into it:

```powershell
& "C:\Program Files\PostgreSQL\18\bin\createdb.exe" -U postgres bragadesk_restored
& "C:\Program Files\PostgreSQL\18\bin\pg_restore.exe" -U postgres -d bragadesk_restored "C:\path\to\your-backup.dump"
```

Then write `Database=bragadesk_restored` in `ConnectionStrings__DefaultConnection`, in both parts of `launchSettings.json`, and start the app. Look around: is everything there? Then go on with this database.

Try this once before you need it.

## Updating

1. Stop the app with **Ctrl+C**.
2. Get the new version: `git pull`, or unpack the new ZIP file into a new folder.
3. Start the app: `.\tools\dev.ps1`

If the new version needs changes in your database, `dev.ps1` makes a backup first and says where it is. Then the app makes the changes. If the backup fails, nothing is started and nothing is changed. If a change fails, all of it is undone.

If the browser still shows the old version, a message offers **Reload**.

## Running the tests

The tests never use your database. They make their own on the same PostgreSQL, with a name that starts with `bd_test_`, and delete it at the end. No test ever reaches a real mail server or the real AI.

| What | Command | Time, about |
|---|---|---|
| The server part | `dotnet test` | 3 to 4 minutes |
| The part in the browser | `cd src\BragaDesk.PWA`, then `npm test` | 15 seconds |
| The whole app in a real browser | `.\tools\e2e.ps1` | 6 to 10 minutes |

- Run `npm test` after you have started the app once, or run `npm ci` in that folder first.
- `.\tools\e2e.ps1 -Grep "import"` runs only the tests with that word in their name. The first time it downloads a test browser.
- `.\tools\e2e.ps1 -Grep "import" -Repeat 10 -Workers 8` runs them 10 times with the computer busy, to find a test that fails only sometimes.
- `.\tools\e2e.ps1 -Published` makes the folder for a server and tests it on your computer, as a server would run it. About 1 minute.
- `.\tools\e2e.ps1 -Demo` does the same for a public demo ([DEPLOY.md](docs/DEPLOY.md), step 12). About 2 minutes.
- `.\tools\e2e.ps1 -Pictures` makes the pictures of this page and of the introduction again.
- `.\tools\ai-check.ps1` tests the **real** AI. It costs a little money, and asks before it starts.
- One test of the server part checks `migration-script.ps1`. It needs a small tool: `dotnet tool install --global dotnet-ef --version "10.0.*"`. The app itself doesn't.
- The tests need a PostgreSQL user who may create databases and users. `postgres` may. To use another server for the tests, put its connection string into the environment variable `BRAGADESK_TEST_PG`.

## Common problems

| What you see | What to do |
|---|---|
| `running scripts is disabled on this system` | Do step 2 of the setup. |
| `... is not digitally signed` | The files came from a ZIP file. Run the `Unblock-File` line of step 2. |
| `PostgreSQL does not answer` | It is not installed, or not running. Press the Windows key, type `services`, open it, find `postgresql-x64-18` and press Start. |
| `password authentication failed` | The password in `ConnectionStrings__DefaultConnection` is wrong. It is the one you chose when you installed PostgreSQL. |
| `The database could not be asked` | PostgreSQL is not running (see above), or the password in `launchSettings.json` is not the right one. |
| `Create an empty database with this name, and start again` | The user in your settings may not create databases. Let somebody who may do it, or use the user `postgres`. |
| `There is already a database called "..."` | In `ConnectionStrings__DefaultConnection`, the name after `Database=` has other capital letters than your database. Write it exactly as in the message. |
| `This database holds tables of another program` | Write another name after `Database=` in `ConnectionStrings__DefaultConnection`. The app creates it. |
| `The backup failed, so nothing was started` | The line below it says why. Often the disk is full. To save the backup in another place: `.\tools\dev.ps1 -BackupFolder D:\backups` |
| `The database could not be updated` | Nothing was changed, and the version you had before still works. Please open an [issue](https://github.com/ForgeEngineer/BragaDesk/issues) with the name of the step in the message. |
| `A compatible .NET SDK was not found` | Install the .NET SDK 10.0.405 or a newer 10.0.4xx. |
| You are the only manager and forgot your password | Run `.\tools\reset-password.ps1 -Email you@your-business.example`. It prints a link that works once, for 1 hour. Open it while the app runs. |
| The app says that it is being updated | `Database__UpdateAtStart` is `false` in your settings. Take the line out and start again, or run the file of `.\tools\migration-script.ps1` in pgAdmin. |
| `Port 7263 is already in use` | The app is already running in another window. Close that one first. |
| `Port 4200 is already in use`, but the app is not running | Another program uses it. Write another number, for example `https://localhost:4300`, in `Client__Origin`, in both parts of `launchSettings.json`. |
| The browser warns about the certificate | Close all browser windows and open the app again. If it stays, run `dotnet dev-certs https --trust`, delete the folder `ssl`, and start the app again. |
| `Create an account` is missing on the sign-in page | Set `Auth__AllowRegistration` to `true` and start again. |
| Settings says that email can't be connected yet | Set `DataProtection__KeysPath` to a full path outside the project, and start again. |
| An invite link doesn't open on another computer | The app runs only on yours. See [Working as a team](#working-as-a-team). |
| Somebody forgot their password | A manager makes a link for a new one, on the page **Team**. The only manager of an account can't do this for themselves, so keep that password safe. |
| The mailbox test fails | Read the message: it says which part. Most often the mail provider wants an app password. |
| The AI says it is not set up | The key or one of the two models is missing. See [Turning on the AI](#turning-on-the-ai). |

## For engineers: how it is built

One web API, one browser app, one database. Everything runs on the same computer. The server part follows **Clean Architecture**, with **CQRS**: reading and changing are separate, and each use case is one small class.

```
Browser (Angular PWA, https://localhost:4200)
   │  /api, passed on by the Angular dev server
   ▼
BragaDesk.API ── ASP.NET Core 10: thin controllers, sign-in, error answers, background check for replies
   ▼
BragaDesk.Application ── CQRS: one command or query for each use case (MediatR), validation, interfaces
   ▼
BragaDesk.Domain ── entities and rules, no dependencies: the order of Today, amounts and dates, the email footer
   ▲
BragaDesk.Infrastructure ── EF Core and PostgreSQL, Identity, mail (MailKit), AI (Anthropic SDK), Excel files
```

What to know before you change something:

- **Dependencies point inward.** Tests in `tests/BragaDesk.ArchitectureTests` fail when the domain learns about the database, or a controller does more than send a request.
- **Several businesses can share one database.** Every row has an account. The account comes from the sign-in, never from the request, and a filter in the database context applies it to every query. Another account's record is "not found".
- **Business errors are return values** (`Result<T>`), turned into ProblemDetails with a stable `code`.
- **Today is built by plain rules**, not by AI: `Domain/Today/TodayEngine` gets the facts and the date, and always gives the same order.
- **The AI only proposes.** Our code checks its answer: a date or an amount is kept only if it is in the text of the user. Nothing is saved until the user confirms.
- **One way out for email** (`EmailSender`). Every email is saved before it is sent, with a key, so the same press can never send it twice. There is no queue and no automatic second try.
- **The browser app** uses standalone components and signals, with its own styles and no component library. The access token is in memory only.
- **The help is text**: Markdown files in `src/BragaDesk.PWA/src/app/help`. Tests fail when a page or window has no help, when a link leads nowhere, or when the help names a button that is no longer there.
- **The name of the app** is defined once, in `src/BragaDesk.PWA/src/app/app-info.ts`. Starting or building the app copies it to the page title, the manifest and the title of this file.

| Folder | What is in it |
|---|---|
| `src/` | The five projects above |
| `tests/` | Architecture, unit and integration tests, and `e2e` (Playwright) |
| `tools/` | The scripts used on this page, and `public-check.ps1`, which looks for anything private before the files are published. `places.ps1` makes the lists of cities and ZIP codes again from the files of the US Census Bureau |
| `seed/` | Invented sample files, and the prices of the AI models |
| `docs/` | How to put it on a server, short setup notes, and the pictures |
| `CLAUDE.md` | All rules and decisions, in detail. Read it before you change code. |

## Bugs and ideas

- **Bugs:** open an [issue](https://github.com/ForgeEngineer/BragaDesk/issues). Say what you did, what you expected and what happened.
- **Questions and ideas:** use [Discussions](https://github.com/ForgeEngineer/BragaDesk/discussions).
- **Changes:** pull requests are closed for now. You're welcome to fork BragaDesk and make it yours under the [license](LICENSE.md). Have an idea? Share it in Discussions.
- **Security problems:** never in public. Report them privately at <https://github.com/ForgeEngineer/BragaDesk/security>.

Never include real customer data, passwords or keys. Check your screenshots too.

## License

Copyright 2026 Luis Bragagnolo. This project is free, with the full source code, under the [PolyForm Shield License 1.0.0](LICENSE.md).

Under PolyForm Shield 1.0.0, anyone can use it, modify it, and share copies, including modified copies. What they cannot do is provide a product that competes with it.

- **Keep the name and the notice.** Every copy, changed or not, keeps the license and this line, including on the About page of the app:

  > Required Notice: Copyright 2026 Luis Bragagnolo (https://github.com/ForgeEngineer)

- **It comes as it is.** There is no warranty and no guaranteed support, and you use it at your own risk. As far as the law allows, Luis Bragagnolo is not responsible for any loss or damage from using it, such as lost data, lost money or lost business. Keep your own backups.
- The packages it uses have their own licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

This is a summary. What counts is the text of the [license](LICENSE.md).
