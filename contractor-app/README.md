# contractor-app

Windows app for contractors' daily site reports, warehouse, invoices, piping and documents: Persian, right to left, Shamsi dates, white and dark themes. One .exe and one SQL Server database.

![Daily report screen](screenshot.png)

| Folder | What it is |
|---|---|
| `App` | The Windows app (WinForms, .NET 10) |
| `Api` | The web service for people outside the office network (ASP.NET Core) |
| `Core` | Data model, rules, the SQL Server, local and sample stores, exchange files, import from the old system, print pages |
| `Tests` | Tests for `Core` and `Api` |

## How it gets its data

Everything goes through `IReportStore`. The login screen picks one:

| Choice | Store | Used by |
|---|---|---|
| اینترنت | `ApiClient` to the web service, HTTPS only | contractors on site |
| شبکه دفتر | `SqlStore` straight to SQL Server | the office |
| بدون اتصال | `LocalStore`, one file on this computer | contractors without a connection, who send files |
| داده نمونه | `SampleStore`, in memory | a look around |

Every person has a SQL Server login in the role `app_office` (everything) or `app_contractor` (the daily report). The app stores no password. `Registers.cs` lists every table and column the register screens may touch; a new list is one entry there.

## Run

Needs the .NET 10 SDK. The app needs Windows.

```
dotnet run --project App
dotnet publish App -c Release -r win-x64 -o out     # the one ContractorApp.exe
dotnet run --project Api --urls http://localhost:5080 --environment Development     # sample data, login demo / demo
dotnet test Tests
```

The web service reads its database from the environment variable `ConnectionStrings__Database` and does not start without it outside Development. Use a login in `app_office`, never an administrator. SQL Server itself must not be reachable from the internet.

Tests against a real server run only when these are set, and only a throwaway server should be used:

- `CONTRACTOR_TEST_SQL`: administrator connection string; makes and drops its own databases and logins.
- `CONTRACTOR_TEST_DB`: connection string of a database prepared by the import; adds and removes rows dated 2090.

## Bringing in the old system

On the login screen, شبکه دفتر, then راه‌اندازی پایگاه داده, signed in as a SQL Server administrator. Name a new database and pick a full backup of the old one. The first run creates the new database with roles and logins; later runs add, update and delete only what changed in the old system, and keep rows that were edited in the new one. A database this tool did not make is never touched.

## Updates and releases

The installed app looks for a newer version at every start, downloads it in the background and installs it at the next start ([Velopack](https://velopack.io)). It asks the public repository in `Core/Updates.cs` first. If GitHub fails, it asks the web service, which copies the newest version from GitHub every hour. The office server therefore needs to reach GitHub; if it cannot, copy the newest `.nupkg` files and `releases.win.json` from `Releases/` into `C:\ProgramData\ContractorApp\updates` by hand. `Updates__Folder` moves that folder.

```
./release.sh 1.2.0                         # builds Releases/, publishes nothing
RELEASE_TOKEN=... ./release.sh 1.2.0       # also publishes to the release repository
```

The GitHub workflow **Release contractor app** runs the tests and then this script; it needs the secret `RELEASE_TOKEN` in this repository, and GitHub shows its Run button only once the file is on `main`. Without the workflow, the script runs on Linux or macOS with the .NET 10 SDK and `zstd`. The token needs write access to the contents of the release repository only. That repository holds installers and never source code. People install once with `ContractorApp.Desktop-win-Setup.exe`, without administrator rights; a bare `ContractorApp.exe` does not update itself.

The files are not signed with a certificate, so Windows SmartScreen warns at the first install.

## Not done yet

- The invoice reports of the old system; every list prints as a table for now.
- Changing one's own password inside the app; an administrator can set a new one.
- `Weather.SiteStatus` holds the weather and `WorkShift` the shift. The matching table was empty, so this reading needs confirming.
