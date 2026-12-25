#:project ../../contractor-app/Core/Core.csproj
#:property PublishAot=false
// Temporary, only for the check of a contractor's day. make <server connection>: an old office database with made-up content, prepared for the app. day <connection> <date>: what the office has for a day.
using System.Text.Encodings.Web;
using System.Text.Json;
using ContractorApp.Core;
using Microsoft.Data.SqlClient;

async Task Sql(string connection, string sql)
{
    await using var c = new SqlConnection(connection);
    await c.OpenAsync();
    await new SqlCommand(sql, c).ExecuteNonQueryAsync();
}
static string Q(string text) => $"N'{text.Replace("'", "''")}'";

if (args[0] == "make")
{
    var db = new SqlConnectionStringBuilder(args[1]) { InitialCatalog = "OfficeSample" }.ConnectionString;
    await Sql(args[1], "CREATE DATABASE OfficeSample COLLATE Persian_100_CI_AI");
    foreach (var r in Registers.All.Where(r => !r.ReadOnly))
        await Sql(db, $"CREATE TABLE {r.Name} ({r.Id} int IDENTITY PRIMARY KEY, {string.Join(", ", r.Columns.Where(c => !c.Side).Select(c => $"{c.Name} {c.Kind switch { Kind.Int => "int", Kind.Decimal => "decimal(9,2)", Kind.Date => "date", Kind.Bool => "bit", _ => $"nvarchar({c.Size})" }}"))}{(r.RowVersion ? ", RV rowversion" : "")})");
    await Sql(db, """
        CREATE TABLE Tbl_Narrative (ID int IDENTITY PRIMARY KEY, ReportNo nvarchar(20), ReportDate date, Caption nvarchar(50), Unit nvarchar(50), Activity nvarchar(50), Description nvarchar(500), Tag nvarchar(50), Eleman nvarchar(50),
            Axis nvarchar(50), Uom nvarchar(50), Qty decimal(9,2), FinalText nvarchar(2000), UserData nvarchar(50), SubContractor nvarchar(50), RV rowversion);
        CREATE TABLE Tbl_ManPower (ID int IDENTITY PRIMARY KEY, ReportDate date, JobID int, LocalDay int, LocalNight int, LocalRest int, NonLocalDay int, NonLocalNight int, NonLocalRest int);
        CREATE TABLE Tbl_Machinary (ID int IDENTITY PRIMARY KEY, ReportDate date, MachinID int, DayQty int, NightQty int, IdleQty int, RepairQty int, RV rowversion);
        CREATE TABLE Tbl_WeatherDaily (ID int IDENTITY PRIMARY KEY, ReportNo nvarchar(20), ReportDate date, SiteStatus nvarchar(20), WorkShift nvarchar(20), TempMin nvarchar(5), TempMax nvarchar(5), RV rowversion);
        CREATE TABLE Tbl_CommentPlanning (ID int IDENTITY PRIMARY KEY, ReportNo nvarchar(20), ConcernsFirst nvarchar(500), ConcernsSecond nvarchar(500), CommentHSE nvarchar(500));
        CREATE TABLE Tbl_Users (UserID nvarchar(10) NOT NULL, UserName nvarchar(50) NOT NULL, Pass nvarchar(50), Department nvarchar(50), Active bit, RV rowversion, PRIMARY KEY (UserID, UserName));
        INSERT Tbl_Users (UserID, UserName, Pass, Department, Active) VALUES ('101', N'کاربر دفتر', 'Office-1', 'Planning', 1), ('102', N'مدیر دفتر', 'Office-2', 'Administration', 1);
        """);
    var sample = new SampleStore(new(2026, 1, 1));
    var lists = await sample.GetLookups();
    var lines = lists.JobTitles.Select((j, i) => $"INSERT Tbl_JobTitle (JobTitleFA, Department, DirectIndirect, SortDep, SortJob) VALUES ({Q(j.Name)}, {Q(j.Department)}, '{(j.Direct ? "Direct" : "Indirect")}', '1', '{i + 10}')")
        .Concat(lists.Machines.Select((m, i) => $"INSERT Tbl_Machin (MachinFA, Department, SortNo) VALUES ({Q(m.Name)}, {Q(m.Department)}, '{i + 10}')"))
        .Concat(lists.Units.Select(u => $"INSERT Tbl_Unit (UnitName) VALUES ({Q(u)})")).Concat(lists.Uoms.Select(u => $"INSERT Tbl_UOM (UnitFa) VALUES ({Q(u)})"))
        .Concat(lists.Contractors.Select(c => $"INSERT Tbl_Contractor (ConName) VALUES ({Q(c)})"))
        .Concat((await sample.GetRows("Tbl_Kala", "", 0)).Rows.OrderBy(r => r.Id).Select(r => $"INSERT Tbl_Kala (ItemName, ItemFarsi, ItemCode, Size, Uom) VALUES ({string.Join(", ", r.Values.Take(5).Select(Q))})"))
        .Append($"INSERT Tbl_WeatherDaily (ReportNo, ReportDate, SiteStatus) VALUES ('SR-0100', '{DateTime.Today.AddDays(-7):yyyy-MM-dd}', N'آفتابی')");
    await Sql(db, string.Join(";\n", lines));
    await using var old = new OldSystem(db);
    Console.WriteLine("notes: " + string.Join(" | ", await old.UseInPlace()));
}
else
{
    var store = new SqlStore(args[1], "check", null);
    var (lists, day) = (await store.GetLookups(), await store.Get(DateOnly.Parse(args[2])));
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        day.ReportNo, Weather = $"{day.Weather.SiteStatus}|{day.Weather.WorkShift}|{day.Weather.TempMin}|{day.Weather.TempMax}", Notes = $"{day.Comments.Client}|{day.Comments.Contractor}|{day.Comments.Hse}",
        Work = day.Narratives.Select(n => $"{n.SubContractor}|{n.Caption}|{n.Unit}|{n.Activity}|{n.Description}|{n.Tag}|{n.Eleman}|{n.Axis}|{n.Qty:0.##}|{n.Uom}"),
        People = day.ManPower.Select(m => $"{m.SubContractor}|{lists.JobTitles.Find(j => j.Id == m.JobId)?.Name}|{m.LocalDay}|{m.LocalNight}|{m.LocalRest}|{m.NonLocalDay}|{m.NonLocalNight}|{m.NonLocalRest}"),
        Machines = day.Machinery.Select(m => $"{m.SubContractor}|{lists.Machines.Find(x => x.Id == m.MachinId)?.Name}|{m.DayQty}|{m.NightQty}|{m.IdleQty}|{m.RepairQty}"),
        Goods = (await store.GetRows("Tbl_WareHouseInput", "", 0)).Rows.Select(r => string.Join('|', r.Values)),
    }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = args.Length > 3 }));
}
