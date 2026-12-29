# Putting BragaDesk on a server

For somebody who can upload files and change settings on a hosting page. You need no command line on the server.

One folder is uploaded. It holds the app and its server part, at one address. The app makes its tables by itself.

## The short version

1. At your hosting or database provider, create a **new, empty** PostgreSQL database. Copy its connection string.
2. On your computer, in the folder of the project, run `.\tools\publish.ps1`. For the public demo: `.\tools\publish.ps1 -Demo`. The first time it asks for the address of your site and for the connection string. For a normal installation it also asks for a folder on the server.
3. Upload what is inside the new folder to the website folder of your hosting.
4. Open your address. The first start can take a minute.
5. Not for the demo: press **Create an account**. Then write `false` for `Auth__AllowRegistration`, in `web.config` on the server and in your settings file.

**An update:** back up the database, run the same command (it asks nothing now), and follow the three lines it prints.

Everything below is for whoever needs more: what the server must have, Cloudflare, every setting, and what to do when something doesn't work.

## 1. Before you start

On the server you need:

- Windows hosting with IIS and the **.NET 10 hosting bundle**, with ASP.NET Core **10.0.16 or newer**.
- A database with **PostgreSQL 18**, and its connection string.
- A folder that visitors can't open, next to the website folder and not inside it. The app must be able to write there.
- Your address on **Cloudflare**, for example `app.your-business.example`.

On your own computer you need the project, set up as the [README](../README.md) says, and pgAdmin (it comes with PostgreSQL).

If your hosting has a switch called "Load User Profile" for the application pool, turn it on. Without it mailboxes may not work. Everything else does.

## 2. Database

Create an empty database, with a user of its own that owns it. That is all: when the app starts it makes the tables, and after an update it changes them.

- If the user may create databases, not even that is needed. The app creates it.
- The app looks before it changes anything. If the database holds another program, or belongs to the demo, it refuses to start and changes nothing.
- All changes of an update are made together. If one fails, all are undone, and `logs\start-problem.txt` names the step.
- A database that is newer than the app is never changed.
- For PostgreSQL, `Shop` and `shop` are two different names. If there is already a database whose name differs only in capital letters, the app creates none, does not start, and asks in `logs\start-problem.txt` whether you meant that one.

**By hand instead:** write `false` for `Database__UpdateAtStart` in your settings file. Then make the file with the tables with `.\tools\migration-script.ps1` (it needs `dotnet tool install --global dotnet-ef --version "10.0.*"`), open it in the **Query Tool** of pgAdmin, on the right database, and press **Execute**. At the end it shows the newest step and "The tables are ready." It does only what is missing, so you may run it again. Do this before the first start, and in every update while the app is stopped.

If your provider offers several ways to connect, take the direct one or the one called **session** pooler. Don't use the one called "transaction" pooler: the app was not made for it.

## 3. Settings

`publish.ps1` asks for what it can't know, makes the signing key, and saves everything in your user folder, outside the project: `BragaDesk-server-settings.json`, or `BragaDesk-demo-settings.json` for the demo. To change something later, change it there and publish again.

You can also write the file yourself: copy `docs\server-settings.example.json` to a folder **outside** the project, replace every `CHANGE_ME`, and use `-Settings`, as in step 4.

| Setting | Required | What to write |
|---|---|---|
| `ConnectionStrings__DefaultConnection` | Yes | How to reach the database. `SSL Mode=Require` encrypts the way to it. If your provider gives you its certificate, `SSL Mode=VerifyFull;Root Certificate=...` also checks that it is the right server. |
| `Client__Origin` | Yes | The address people open, with `https://` and nothing after the name. |
| `Jwt__Issuer`, `Jwt__Audience` | Yes | Any short name. The same one for both is fine. |
| `Jwt__SigningKey` | Yes | A long random text, made for this server only. `publish.ps1` makes it. Never the one from your computer. |
| `DataProtection__KeysPath` | Yes | The full path of the folder from step 1. The keys that lock the mailbox passwords go there. |
| `Proxy__Networks` | Behind Cloudflare | The address ranges of Cloudflare. The example has those of December 2026. The current list: <https://www.cloudflare.com/ips/>. Without it all visitors share one limit for signing in. |
| `Auth__AllowRegistration` | No (no) | `true` until you made your account, then `false`. |
| `Database__MaxConnections` | No (10) | The most connections to the database at once. |
| `Database__UpdateAtStart` | No (true) | `false` if you make the tables by hand (step 2). |
| `Demo__Enabled` | No (false) | `true` only for a public demo. Read step 12 first. |
| `Anthropic__ApiKey`, `Anthropic__CaptureModel`, `Anthropic__DraftModel` | Only for the AI | As in the [README](../README.md#every-setting-explained). |

This file holds your passwords. Keep a copy in a safe place, and never send it to anybody.

## 4. Publish

```powershell
.\tools\publish.ps1
```

Or `.\tools\publish.ps1 -Demo`, or with a file of your own `.\tools\publish.ps1 -Settings C:\private\server-settings.json`.

It makes a new folder inside `publish`, and says what to do next. It stops if something private from your computer got into the folder.

The settings are now in the file `web.config` in that folder. So the folder is private too.

## 5. Upload

1. Upload **what is inside** the new folder to the website folder of your hosting.
2. Check that the application pool uses "No Managed Code", if your hosting lets you choose.

## 6. Cloudflare

| Where | What to choose |
|---|---|
| DNS | Your address points to the server, with the proxy on (the orange cloud). |
| SSL/TLS | **Full (strict)**. The server needs a certificate for this: your hosting's, or an origin certificate of Cloudflare. |
| Edge certificates | **Always Use HTTPS** on. |
| Rules, for `www` | Under **Rules**, use the template **Redirect from WWW to root**. It needs a DNS record for `www` with the proxy on: type `A`, name `www`, address `192.0.2.1` (a placeholder, nobody is sent there). |
| Caching, Browser Cache TTL | **Respect Existing Headers**. Make no rule that caches everything. |
| Speed and Scrape Shield | **Rocket Loader** off. **Email Address Obfuscation** off. They change the page, and the app then refuses to run it. |
| Web Analytics | Without the automatic script. |

**The address with `www` must lead to the main address.** The app accepts only one address, the one in `Client__Origin`. Whoever opened the app under the other one could look at the page and not sign in. If your main address is the one with `www`, choose the template **Redirect from root to WWW** instead.

If your hosting can refuse visitors who don't come through Cloudflare, turn that on, with the same address ranges.

## 7. First start

1. Open your address. The app makes its tables now, so the first time may take up to a minute.
2. Press **Create an account**. This is the account of your business.
3. Write `false` for `Auth__AllowRegistration` in your settings file, and the same in `web.config` on the server. Saving `web.config` restarts the app.

**It does not open?** Look into the folder `logs` on the server:

- `start-problem.txt` names the setting that is missing or wrong, or says what is the matter with the database.
- `log-(date).txt` says what happened since.
- If both are missing, the app never ran. Check the hosting bundle. Then write `stdoutLogEnabled="true"` in `web.config`, open the address once, and look for a file that starts with `stdout`. Turn it off again afterwards.

## 8. Check that it works

- [ ] `https://your-address/health` answers.
- [ ] `http://your-address` leads to `https://`.
- [ ] Your address with `www.` in front leads to the one without it.
- [ ] Open a company and reload the page. The same company is there.
- [ ] Sign out and in again.
- [ ] Settings, **Email**: save and test your mailbox.
- [ ] **Team**, in the menu: the link you make opens on another computer.
- [ ] The newest `log-(date).txt` has no line with "Error". A warning about `Proxy:Networks` means that a range is missing.

**The server sleeps** when nobody uses the app. Then the first page takes longer and says so. Replies to your emails are read when it wakes up, not before.

## 9. Update

1. Make a backup of the database (step 11).
2. Get the new version of the project, and do step 4 again.
3. Upload `app_offline.htm` from the folder `publish` into the website folder. Visitors now see "Back in a moment".
4. Keep the old version: copy the website folder on the server, or keep the folder you published last time.
5. Upload the new files over the old ones. Leave `logs` alone.
6. Delete `app_offline.htm` on the server, and open your address. The app updates its tables before it answers.

Whoever has the app open or installed sees "A new version is ready." with a button.

**The update of the database failed?** Then the app does not start, and `logs\start-problem.txt` names the step. Nothing was changed. Go back to the previous version (step 10).

**The app says that it is being updated, and it stays like this?** The newest `log-(date).txt` says why. Either `Database__UpdateAtStart` is `false` and the file was not run, or the database was used by a newer version of the app before.

## 10. Go back to the previous version

1. Upload `app_offline.htm`.
2. Put the files of the previous version back.
3. Delete `app_offline.htm`.

The database can usually stay as it is. The log then says that its tables are newer. If the old version does not work with it, restore the backup you made before the update into a **new** database, and write that one into `web.config`. What was written since the backup is then missing.

## 11. Backups

Keep these three, in another place than the server:

- **The database.** In pgAdmin: right-click it, **Backup**, format **Custom**. Every week, and before every update. Many providers also make backups by themselves: look how to get one back before you need it.
- **Your settings file.**
- **The folder in `DataProtection__KeysPath`.** On another server it may not work. Then every user writes their mailbox password again. Nothing else is lost.

## 12. A public demo

For a site where anybody can try the app with invented customers. **It is a server of its own, with a database of its own. Never turn it on where your real customers are.**

- At its first start the demo marks its database. It only accepts an **empty** one. If there is any account in it, the app does not start.
- A marked database never works for a normal installation again. The app refuses to start.
- Every account in it ends: after 24 hours with "Look around", after 7 days with "Create an account". Then the app deletes it, with everything in it.

Do steps 1 to 6 as above, with these differences:

1. Make a **new, empty** database, with a user that can open no other one. Don't call it `bragadesk`: `publish.ps1` refuses that name for a demo, and also a database on `localhost`.
2. Publish with `.\tools\publish.ps1 -Demo`. It has a settings file of its own, with `Demo__Enabled` on and a signing key of its own.
3. The demo never uses `DataProtection__KeysPath` or anything that starts with `Anthropic__`. If they are in the file, `publish.ps1` leaves them out of `web.config` and says so.
4. `Auth__AllowRegistration` has no effect. The demo has its own form.
5. `Client__Origin` must be the exact address people open. The title and the picture of a shared link use it.

| Setting | Normal value | What it does |
|---|---|---|
| `Demo__MaxAccounts` | 500 | The most demo accounts at once. When it is full, visitors are told so. |
| `Demo__LookAroundPerHour` | 20 | How often one visitor address can press "Look around" in an hour. |
| `Demo__RegisterPerHour` | 20 | The same for "Create an account". |

`Proxy__Networks` matters even more here: without it all visitors share one limit.

After the first start, instead of the list in step 8:

- [ ] `https://your-address/health` answers.
- [ ] Your address shows the first page, with a picture of Today.
- [ ] **Look around** opens Today in a few seconds, and the thin line at the top has a date.
- [ ] In a private window, **Look around** opens another account: what you wrote in the first is not there.
- [ ] The newest log says "This is the public demo".
- [ ] Share the address in a draft of a post. The title, the text and the picture appear. If an old preview appears, use the tool of that site for checking a link: it reads the page again.

Ended accounts are deleted at every start, every hour while the app is awake, and when somebody starts a new demo. If the server sleeps, they are deleted when it wakes up. Nobody can use them in the meantime.

A backup of the demo is not needed. To start over, use another new, empty database.

## The only manager forgot their password

On your own computer, with your settings file:

```powershell
.\tools\reset-password.ps1 -Email name@your-business.example -Settings "$env:USERPROFILE\BragaDesk-server-settings.json"
```

It prints a link that works once, for 1 hour. Whoever has it can choose the password, so give it only to that person. Your computer must be able to reach the database.
