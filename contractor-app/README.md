# contractor-app

Windows app for contractors' daily site reports: Persian, right to left, Shamsi dates, white and dark themes. First version, on made-up sample data.

![Daily report screen](screenshot.png)

| Folder | What it is |
|---|---|
| `App` | The Windows app (WinForms, .NET 10) |
| `Api` | The web API the app talks to (ASP.NET Core) |
| `Core` | Report model, validation, Shamsi dates and the sample data, shared by both |
| `Tests` | Tests for `Core` and `Api` |

## Run

Needs the .NET 10 SDK. The app needs Windows.

```
dotnet run --project App                                  # sample data, no server
dotnet run --project Api --urls http://localhost:5080     # the API
dotnet run --project App -- http://localhost:5080         # the app against the API, login demo / demo
dotnet test Tests
```

The app accepts a plain `http` address only for the same computer, because passwords are sent at login.

## Not done yet

- Reports are kept in memory and lost when the program stops. The SQL Server store replaces `SampleStore` behind `IReportStore`.
- The API knows one made-up user. It must read real users before it is reachable from other machines.
- `Weather.SiteStatus` holds the weather and `WorkShift` the shift. The matching table is empty today, so this reading of the two columns needs confirming.
- Warehouse, invoices and documents, printed reports, and automatic updates.
