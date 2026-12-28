# Setting up BragaDesk on a development machine

The short version, for somebody who knows the tools. The [README](../README.md) explains every step.

You need: Windows, the .NET SDK in `global.json`, the ASP.NET Core runtime **10.0.16 or later**, Node.js, and PostgreSQL 18 running locally. `mkcert` is optional (without it the scripts use the ASP.NET Core development certificate).

1. Create an empty PostgreSQL database named `bragadesk`.
2. Copy `src/BragaDesk.API/Properties/launchSettings.example.json` to `launchSettings.json` in the same folder and replace every `CHANGE_ME`:
   - `ConnectionStrings__DefaultConnection`: your PostgreSQL user and password.
   - `Jwt__SigningKey`: a long random text of your own (at least 32 characters).

   - `Anthropic__ApiKey`: optional. Without it the app works normally and AI says it is off. The two `Anthropic__…Model` lines are needed with it.

   - `DataProtection__KeysPath`: needed to connect a mailbox. The full path of a folder OUTSIDE this repository, for example `C:\\Users\\you\\BragaDesk-keys` (in this file every `\` is written twice). The app creates the folder. It holds the keys that encrypt your mailbox password: they only work for your Windows user on this computer, and without them the password must be typed again. Without this setting everything else works and Settings says email can't be connected yet.

   `launchSettings.json` holds secrets. It is git-ignored and must never be committed.
   Keep a copy at `C:\Users\<you>\BragaDesk-launchSettings-copy.json`, outside the repository. If the file ever goes missing, `tools/dev.ps1` puts it back from there and says so. It never overwrites an existing one.
3. Apply the migrations: `./tools/ef.ps1 database update`. Do this again whenever a new migration arrives.
4. Start everything: `./tools/dev.ps1`.
5. To use AI: Settings → AI → turn it on. It is off at first.
6. To send email from the app: Settings → Email. Write your address, press "Suggest servers", type the password (many providers want an *app password*), save, and press "Send me a test email". Your postal address must be filled in too (Settings → Account).

## Tests

- .NET: `dotnet test`. The integration tests make and drop their own `bd_test_` database; they never use `bragadesk`.
- PWA unit tests: `npm test` in `src/BragaDesk.PWA`.
- The whole app in a browser: `npm run smoke` in `tests/e2e`, or `./tools/e2e.ps1` (the same thing). `./tools/e2e.ps1 -Published` tests the folder for a server instead ([DEPLOY.md](DEPLOY.md)), and `-Demo` the same folder as a public demo. The report is `tests/e2e/report/index.html`.
- The real AI: `./tools/ai-check.ps1`. Needs your key, shows the estimated cost and asks before starting. The API need not be running. Run it after changing a prompt, a schema or a model. `-Repeat 3` asks every text three times and shows which answers change.
