# contractor-app

Windows app for contractors' daily site reports, warehouse, invoices, piping and documents: Persian, right to left, Shamsi dates, white and dark themes. One .exe and one SQL Server database.

![Daily report screen](screenshot.png)

| Folder | What it is |
|---|---|
| `App` | The Windows app (WinForms, .NET 10) |
| `Core` | Data model, rules, the SQL Server, local and sample stores, exchange files, import from the old system, print pages |
| `Tests` | Tests for `Core` |

## How it gets its data

Everything goes through `IReportStore`. The login screen picks one:

| Choice | Store | Used by |
|---|---|---|
| شبکه دفتر | `SqlStore` straight to SQL Server | the office |
| بدون اتصال | `LocalStore`, one file on this computer | contractors, who send files |
| داده نمونه | `SampleStore`, in memory | a look around |

Without a connection, a computer starts with a login file: the office makes one per contractor under خروجی فایل, ساخت فایل ورود پیمانکار. It is a `.gozaresh` file with the lists and the name and no work. Opening it makes the data file, lets the contractor choose the one user name and password of that computer, and locks the computer to بدون اتصال for that contractor. After a forgotten password, a newer login file for the same contractor allows a new choice and the reports stay; a used or older file, or one of another contractor, is refused. The administrator's first password (`ADMIN_HASH`) takes the lock off an office computer that was locked by mistake.

The password is stored as a slow salted hash in the data file. It does not encrypt that file, login files are not signed, and the lock is only a setting of the app, so this keeps people apart who use the app and not someone who opens or edits the files.

 It is `reports.json` in `%LocalAppData%\ContractorApp`, outside the program folder, which updates replace; another place or an existing file can be picked. A file that was used before and is gone is reported and not replaced by an empty one.

Every person has a SQL Server login in the role `app_office` or `app_contractor`. The app stores no password. `Registers.cs` lists every table and column the register screens may touch; a new list is one entry there.

## Who sees what

The office sees everything, unless the access manager says otherwise. A contractor sees, adds, changes and deletes only their own rows, in the daily report and in the registers marked `Open` in `Registers.cs` (goods received, goods lent, invoices with their lines and take-off, fit-up, welds, welders, documents).

- `SqlStore` puts this limit into every query, whatever the caller asks for. The app itself always signs in as the office: contractors have no access to the server and work with بدون اتصال. Logins that an earlier version made for contractors (`app_contractor`, `App_UserContractor`) have no right on any table and are refused.
- A row belongs to the contractor named in it (`Owner` in `Registers.cs`). Tables of the old system without such a column get it from `App_Owner`. Rows brought over from the old system without a name stay with the office until someone there fills in the پیمانکار column.
- On a day shared by several contractors, the first report sets the report number and weather and only the office changes them later. Notes are for the office only.

## Main menu

`Core/OldMenu.cs` holds the main menu as the old program had it: tabs, buttons, order and places. A person's tabs come from the department in `Tbl_Users`; this is a limit of the menu, as it was in the old program, and not of the server. Someone with rights in the access manager gets those rights instead. The department can be read once a SQL Server administrator has run the setup or opened the access manager with this version; until then everybody sees all tabs. What the old program did not have is under سایر بخش‌ها.

## Access manager

مدیریت دسترسی, under the user's name for people signed in through شبکه دفتر, asks for the administrator: user `admin` with their password, or an empty name on a computer whose Windows account is a SQL Server administrator. It holds people, teams and a log of sign-ins and changes. A person has every right, the rights of a team, or rights of their own: each part of the app is hidden, only looked at, or open for entering data.

- `SqlStore` reads the rights at every call, so a change counts at once. The office connects to SQL Server itself, so the same rights are also `DENY` on the person's own login, and no ordinary login can write the tables that hold them (`App_Team`, `App_UserAccess`).
- `admin` is the SQL Server login `app_admin`: owner of this one database and allowed to make logins, but no server administrator. It is made when a SQL Server administrator runs راه‌اندازی پایگاه داده or opens the access manager with their own account. After that its password is changed in the app, with تغییر رمز عبور, and a new release does not set it back.
- Its first password is built into the app as a hash, `ADMIN_HASH`, which is never in this repository. `./admin-hash.py` asks for the password and prints it. Everyone can download the app and try to guess the password from that hash, so `Passwords.Stretch` makes each guess slow; only a long password is safe.

## Printouts

بانک گزارش روزانه is a search over the daily reports of a period of up to a year, by any text in them, the contractor or the person who typed them. One, some or all found days can be printed or saved as PDF or Excel. The Excel file can be filled in and read back: each day in it is compared with the stored one, a new day is added, and a day that differs is replaced only when someone chooses so. An Excel file made by a contractor carries the name of the contractor, so the files of several contractors add up to one day: each adds or replaces only its own rows, and the number, weather and notes the office already has for the day stay. The login file from the office brings the lists and the name of a contractor who works offline; without the name there is no Excel export. PDF files are made by Edge or Chrome, run unseen by the app. Names of people who typed in this app show up once a SQL Server administrator has run the setup or opened the access manager with this version; until then their login shows.

A daily report without a number gets one from its date: every calendar day counts one up, and the text in front and the starting point come from the numbers of the nearest days in the database (`Rules.NumberFor`). The first number ever is typed. It is only proposed until the day is saved, and can be changed.

`Reports.cs` holds the printouts of the old program: activities, machinery and goods for a period, and the eleven invoice sheets. Sheet 07 is filled from goods received, since the old program had no table for it. The project, employer and contractor names on the sheets are typed under سربرگ and stay on that computer.

## Exchange files

One `.gozaresh` file holds the work of one contractor: daily reports of a period and all rows of the open registers. The office's file also brings the lists to pick from. Each row keeps a key while it travels, so a second import adds nothing. A row that differs is shown with its differences and stays as it is until someone chooses to replace it. Deleted rows are not carried over.

## Run

Needs the .NET 10 SDK. The app needs Windows.

```
dotnet run --project App
dotnet publish App -c Release -r win-x64 -o out     # the one ContractorApp.exe
dotnet test Tests
```

SQL Server must not be reachable from the internet.

Tests against a real server run only when these are set, and only a throwaway server should be used:

- `CONTRACTOR_TEST_SQL`: administrator connection string; makes and drops its own databases and logins. This includes the tests of what contractors can reach.
- `CONTRACTOR_TEST_DB`: connection string of a database prepared by the import; adds and removes rows dated 2090.

## Working on the old system's live database

On the login screen, شبکه دفتر, pick the server and the database the old program uses, sign in as a SQL Server administrator, then راه‌اندازی پایگاه داده, پایگاه داده فعلی. This runs once and only adds: the `App_` tables and view, the two roles, and a SQL Server login for each person in `Tbl_Users` with the same name and password. After that both programs work on the same rows. Running it again adds people who are new. Password changes do not carry over between the programs. Take a backup first.

The search for servers finds only those that run the SQL Server Browser service; any other address can be typed.

## Bringing the old system into a separate database

On the login screen, شبکه دفتر, then راه‌اندازی پایگاه داده, انتقال از پشتیبان, signed in as a SQL Server administrator. Name a new database and pick a full backup of the old one. The first run creates the new database with roles and logins; later runs add, update and delete only what changed in the old system, and keep rows that were edited in the new one. A database this tool did not make is never touched.

## Updates and releases

The installed app looks for a newer version at every start, downloads it in the background and installs it at the next start ([Velopack](https://velopack.io)). A bar on the login screen, on the side bar and in درباره برنامه shows the check and the download. A failure is told in درباره برنامه only, since many work without internet. While installing, Velopack shows a small window of its own, in English. It asks the public repository in `Core/Updates.cs`. Where GitHub is blocked, run the newest `ContractorApp.Desktop-win-Setup.exe` by hand; data and settings stay.

```
ADMIN_HASH=... ./release.sh 1.2.0                         # builds Releases/, publishes nothing
ADMIN_HASH=... RELEASE_TOKEN=... ./release.sh 1.2.0       # also publishes to the release repository
```

To publish from any phone or browser, open [**Release contractor app**](https://github.com/chobakk/apps/actions/workflows/release-contractor-app.yml), press **Run workflow** and type the new version. It runs all tests that need no real data, also against a throwaway SQL Server, then this script; if anything fails, nothing is published. Untick **Publish** for a trial run. Installed apps update themselves, so a published version cannot be taken back; fix it with a higher one. If a run fails while uploading, a hidden draft may stay in the release repository: delete it, or use the next number.

Publishing needs the secrets `RELEASE_TOKEN` and `ADMIN_HASH` in this repository; a trial run needs `ADMIN_HASH` too. Without the workflow, the script runs on Linux or macOS with the .NET 10 SDK and `zstd`. The token needs write access to the contents of the release repository only. That repository holds installers and never source code. People install once with `ContractorApp.Desktop-win-Setup.exe`, without administrator rights; a bare `ContractorApp.exe` does not update itself.

The files are not signed with a certificate, so Windows SmartScreen warns at the first install.

## What the developer gets to know

`Core/Reporter.cs` tells the developer's manager app the PC's name, a hashed device code, the app version and when the app was last used, and sends crashes (types and methods, no messages) and the feedback people write in درباره برنامه. No report, name or other data of the app goes with it. In return the manager app can show an announcement, require an update or block a device. It is all off while `ReportSettings.Url` is empty, and without internet the app works as always.

## Not done yet

- `Weather.SiteStatus` holds the weather and `WorkShift` the shift. The matching table was empty, so this reading needs confirming.
