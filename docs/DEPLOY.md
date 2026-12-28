# Putting BragaDesk on a server

For somebody who can upload files and change settings on a hosting page. You need no command line on the server.

One folder is uploaded. It holds the app and its server part, at one address. Do the steps in this order.

## 1. Before you start

On the server you need:

- Windows hosting with IIS and the **.NET 10 hosting bundle**, with ASP.NET Core **10.0.16 or newer**.
- A database with **PostgreSQL 18**, and its connection string.
- A folder that visitors can't open, next to the website folder and not inside it. The app must be able to write there.
- Your address on **Cloudflare**, for example `app.your-business.example`.

On your own computer you need the project, set up as the [README](../README.md) says, and pgAdmin (it comes with PostgreSQL).

If your hosting has a switch called "Load User Profile" for the application pool, turn it on. Without it mailboxes may not work. Everything else does.

## 2. Database

1. Create an empty database, with a user of its own that may create tables in it.
2. On your computer, make the file with the tables:

   ```powershell
   .\tools\migration-script.ps1
   ```

3. In pgAdmin, connect to the new database. Open the **Query Tool**, open the file, and press **Execute**.
4. At the end it shows the newest step and "The tables are ready."

You may run the file again at any time. It does only what is missing. The app never changes the tables by itself.

If your provider offers several ways to connect, take the direct one or the one called **session** pooler. Don't use the one called "transaction" pooler: the app was not made for it.

## 3. Settings

Copy `docs\server-settings.example.json` to a folder **outside** the project. Replace every `CHANGE_ME`.

| Setting | Required | What to write |
|---|---|---|
| `ConnectionStrings__DefaultConnection` | Yes | How to reach the database. `SSL Mode=Require` encrypts the way to it. If your provider gives you its certificate, `SSL Mode=VerifyFull;Root Certificate=...` also checks that it is the right server. |
| `Client__Origin` | Yes | The address people open, with `https://` and nothing after the name. |
| `Jwt__Issuer`, `Jwt__Audience` | Yes | Any short name. The same one for both is fine. |
| `Jwt__SigningKey` | Yes | A long random text, made for this server only. Never the one from your computer. |
| `DataProtection__KeysPath` | Yes | The full path of the folder from step 1. The keys that lock the mailbox passwords go there. |
| `Proxy__Networks` | Behind Cloudflare | The address ranges of Cloudflare. The example has those of December 2026. The current list: <https://www.cloudflare.com/ips/>. Without it all visitors share one limit for signing in. |
| `Auth__AllowRegistration` | No (no) | `true` until you made your account, then `false`. |
| `Database__MaxConnections` | No (10) | The most connections to the database at once. |
| `Demo__Enabled` | No (false) | `true` only for a public demo. Read step 12 first. |
| `Anthropic__ApiKey`, `Anthropic__CaptureModel`, `Anthropic__DraftModel` | Only for the AI | As in the [README](../README.md#every-setting-explained). |

This makes a good signing key:

```powershell
$b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)
```

This file holds your passwords. Keep a copy in a safe place, and never send it to anybody.

## 4. Publish

```powershell
.\tools\publish.ps1 -Settings C:\private\server-settings.json
```

It makes a new folder inside `publish`, and says its version, its size, and which settings are still missing. It stops if something private from your computer got into the folder.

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
| Caching, Browser Cache TTL | **Respect Existing Headers**. Make no rule that caches everything. |
| Speed and Scrape Shield | **Rocket Loader** off. **Email Address Obfuscation** off. They change the page, and the app then refuses to run it. |
| Web Analytics | Without the automatic script. |

If your hosting can refuse visitors who don't come through Cloudflare, turn that on, with the same address ranges.

## 7. First start

1. Open your address. The first time may take up to a minute.
2. Press **Create an account**. This is the account of your business.
3. Write `false` for `Auth__AllowRegistration` in your settings file, and the same in `web.config` on the server. Saving `web.config` restarts the app.

**It does not open?** Look into the folder `logs` on the server:

- `start-problem.txt` names the setting that is missing or wrong.
- `log-(date).txt` says what happened since.
- If both are missing, the app never ran. Check the hosting bundle. Then write `stdoutLogEnabled="true"` in `web.config`, open the address once, and look for a file that starts with `stdout`. Turn it off again afterwards.

## 8. Check that it works

- [ ] `https://your-address/health` answers.
- [ ] `http://your-address` leads to `https://`.
- [ ] Open a company and reload the page. The same company is there.
- [ ] Sign out and in again.
- [ ] Settings, **Email**: save and test your mailbox.
- [ ] **Team**, in the menu: the link you make opens on another computer.
- [ ] The newest `log-(date).txt` has no line with "Error". A warning about `Proxy:Networks` means that a range is missing.

**The server sleeps** when nobody uses the app. Then the first page takes longer and says so. Replies to your emails are read when it wakes up, not before.

## 9. Update

1. Make a backup of the database (step 11).
2. Get the new version of the project, and do step 4 again.
3. Make the file for the database again (step 2).
4. Upload `app_offline.htm` from the folder `publish` into the website folder. Visitors now see "Back in a moment".
5. Keep the old version: copy the website folder on the server, or keep the folder you published last time.
6. Run the file in pgAdmin.
7. Upload the new files over the old ones. Leave `logs` alone.
8. Delete `app_offline.htm` on the server.

Whoever has the app open or installed sees "A new version is ready." with a button.

If you forget the database, the app says that it is being updated, and works again a few seconds after you ran the file.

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

1. Make a **new, empty** database, with a user that can open no other one. Run the file with the tables in it.
2. In a settings file of its own, write `true` for `Demo__Enabled`. Make a new `Jwt__SigningKey`.
3. Leave out `DataProtection__KeysPath` and everything that starts with `Anthropic__`. The demo never uses them. If they are there, `publish.ps1` leaves them out of `web.config` and says so.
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
.\tools\reset-password.ps1 -Email name@your-business.example -Settings C:\private\server-settings.json
```

It prints a link that works once, for 1 hour. Whoever has it can choose the password, so give it only to that person. Your computer must be able to reach the database.
