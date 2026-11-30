using System.Globalization;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using System.Text.Json.Nodes;
using WowDi.IndustrialPlanning;
using WowDi.PreciseScheduling;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Cli.Tests;

public sealed class IndustrialMappedErpTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("wowdi-erp-mapped-");
    private static readonly string Sample = Path.Combine(IndustrialPlanningTests.Samples, "erp-mapped");
    public IndustrialMappedErpTests()
    {
        foreach (string file in Directory.GetFiles(Sample))
            File.Copy(file, Path.Combine(dir.FullName, Path.GetFileName(file)));
    }
    private string PathOf(string name) => Path.Combine(dir.FullName, name);
    private JsonObject Manifest(string kind)
    {
        var result = JsonNode.Parse(File.ReadAllBytes(PathOf(kind + "-csv.json")))!.AsObject();
        result.Remove("expectedFiles");
        return result;
    }
    private string Save(JsonObject obj, string name = "test-map.json")
    {
        File.WriteAllText(PathOf(name), obj.ToJsonString());
        return PathOf(name);
    }
    private void Edit(string file, string old, string replacement)
    {
        var s = File.ReadAllText(PathOf(file));
        Assert.Contains(old, s);
        File.WriteAllText(PathOf(file), s.Replace(old, replacement, StringComparison.Ordinal));
    }
    private static async Task<string> Run(int expected, params string[] args)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var code = await CliApplication.RunAsync(args, output, errors);
        Assert.True(code == expected, output + " " + errors);
        return output.ToString();
    }

    [Theory]
    [InlineData("csv", 9)]
    [InlineData("xlsx", 1)]
    public void SourceRatesQualifiedLotsAndExactMoneyShareOneOriginalProof(string format, int files)
    {
        string path = PathOf("planning-" + format + ".json");
        var bytes = ErpImport.Import(path);
        Assert.Equal(bytes, ErpImport.Import(path));
        var data = StudyWire.Decode<StudyData>(bytes);
        var origin = data.ErpOrigin!;
        Assert.Equal("wowdi.industrial-erp/import-3", origin.Importer);
        Assert.Equal(files, origin.Files.Length);
        foreach (var f in origin.Files) Assert.Equal(StudyWire.Hash(File.ReadAllBytes(PathOf(f.Path))), f.Sha256);
        Assert.Equal(StudyWire.Hash(File.ReadAllBytes(path)), origin.ManifestSha256);
        var order = data.Orders.Single(o => o.Id == "O-MIX");
        Assert.Equal(Q.Of(24), order.Quantity);
        Assert.Equal("ea", order.Unit);
        Assert.Equal(Q.Of(6), order.RevenuePerUnit);
        Assert.Equal(new[] { "A", "B" }, order.EligibleLots);
        var price = Assert.Single(origin.RateSources!, s => s.Table == "orderPrices" && s.Owner == "O-MIX");
        Assert.Equal("synthetic December tariff", price.Source);
        Assert.Equal(3, price.Cell.Record);
        Assert.Equal("SellingPrice", price.Cell.Column);
        Assert.Equal(format == "csv" ? "orderPrices.csv" : "plant.xlsx", price.Cell.File);
        Assert.Equal(format == "csv" ? null : "orderPrices", price.Cell.Sheet);
        var study = IndustrialStudy.Read(bytes);
        var run = StudySolver.Solve(study, "min-net-cost");
        var report = StudyReport.Build(study, run.Evidence!);
        Assert.Equal("ProvenOptimal", report.Verdict.Status);
        Assert.Equal(Q.Of(-234), report.Verdict.Objective);
        Assert.Equal(report.Verdict.Objective, report.Verdict.LowerBound);
        Assert.Equal(Q.Of(288), report.Verdict.Revenue);
        Assert.Equal(Q.Of(54), report.Verdict.CashSpend);
        Assert.Equal(Q.Of(72), report.Verdict.MetricTotals!["emissions"]);
        Assert.Equal(Q.Of(18), report.Verdict.MetricTotals["quality-loss"]);
        var delivery = report.Trace!.Deliveries.ToDictionary(x => (x.Order, x.Lot), x => x.Quantity);
        Assert.Equal(Q.Of(12), delivery[("O-A","A")]);
        Assert.Equal(Q.Of(6), delivery[("O-MIX","A")]);
        Assert.Equal(Q.Of(18), delivery[("O-MIX","B")]);
    }

    [Theory]
    [InlineData("csv", 12)]
    [InlineData("xlsx", 1)]
    public async Task UtcCalendarsAndBothMaintenancePoliciesReplayThroughCli(string format, int files)
    {
        string m = PathOf("schedule-" + format + ".json");
        var raw = ScheduleErpImport.Import(m);
        var source = AdmittedSchedule.Read(raw);
        Assert.Equal(files, source.Original.ErpOrigin!.Files.Length);
        Assert.Equal(new DateTimeOffset(2026,12,1,3,0,0,TimeSpan.Zero), source.Source.Origin);
        Assert.Equal(new[] { new Window(0,25200), new Window(28800,43200) }, source.Source.Workers[0].Available);
        Assert.Equal(6, source.Source.Jobs.Single(j => j.Id == "form").Alternatives[0].Cost);
        string normalized = PathOf("schedule.json"), proof = PathOf("schedule.proof");
        await Run(0, "study","schedule-import-erp",m,"--output",normalized);
        Assert.Equal(raw, File.ReadAllBytes(normalized));
        await Run(0, "study","schedule-solve",m,"--erp","--evidence",proof);
        await Run(0, "study","schedule-verify",m,"--erp","--evidence",proof);
        var replay = ScheduleVerifier.Replay(source, StudyWire.Decode<ScheduleProof>(File.ReadAllBytes(proof)));
        Assert.Equal(new long[] { 0,13,4,1 }, replay.Objective);
        Assert.Equal(replay.Objective, replay.Bound);
        Assert.Equal(297, replay.CheckedAssignments);
        var f = Assert.Single(replay.ConditionForecasts!);
        Assert.Equal(Q.Of(1,3600), f.RatePerSecond);
        Assert.Equal(21600, f.MaintenanceDeadlineSeconds);
    }

    [Theory]
    [InlineData("metricRates.csv","quality-loss,buy-A,0","quality-loss,buy-A,")]
    [InlineData("metricRates.csv","emissions,buy-A,9,2026-11-01,2026-11-30","emissions,buy-A,9,2026-11-01,2026-12-01")]
    [InlineData("metricRates.csv","emissions,buy-B,1,2026-12-01","emissions,buy-B,1,2026-12-02")]
    [InlineData("metricRates.csv","quality-loss,buy-A,0","quality-loss,unknown,0")]
    [InlineData("orderPrices.csv","2026-11-30","2026-12-01")]
    [InlineData("orderPrices.csv","O-A,carton,96","O-A,unknown,96")]
    [InlineData("orderLots.csv","O-MIX,B","O-MIX,A")]
    [InlineData("orderLots.csv","O-MIX,B","unknown,B")]
    [InlineData("orders.csv","DueDate,Cases","DueDate,DueDate")]
    [InlineData("lots.csv","2026-12-03","2026-11-30")]
    public void InvalidPlanningRowsRefuseImport(string file, string original, string invalid)
    {
        string manifest = Save(Manifest("planning"));
        Edit(file, original, invalid);
        Assert.Throws<StudyException>(() => ErpImport.Import(manifest));
    }

    [Fact]
    public void MissingPriceExplicitZeroAndTwoCompetingPriceSourcesAreDistinct()
    {
        string manifest = Save(Manifest("planning"));
        string prices = PathOf("orderPrices.csv");
        var lines = File.ReadAllLines(prices);
        File.WriteAllLines(prices, lines.Where(l => !l.StartsWith("O-A,", StringComparison.Ordinal)));
        var run = StudySolver.Solve(IndustrialStudy.Read(ErpImport.Import(manifest)), "min-net-cost");
        Assert.Equal("NeedsData", run.Status);
        Assert.Contains("orders[O-A].revenuePerUnit", run.Missing);
        File.WriteAllLines(prices, lines.Select(l => l.Replace("O-A,carton,96", "O-A,carton,0")));
        var data = StudyWire.Decode<StudyData>(ErpImport.Import(manifest));
        Assert.Equal(Q.Zero, data.Orders.Single(o => o.Id == "O-A").RevenuePerUnit);
        var doc = Manifest("planning");
        doc["tables"]!.AsArray().Single(x => x!["kind"]!.GetValue<string>() == "orders")!["constants"] =
            new JsonObject { ["revenuePerUnit"] = "0" };
        Assert.Throws<StudyException>(() => ErpImport.Import(Save(doc)));
    }

    [Theory]
    [InlineData("workerWindows.csv","2026-12-01T14:00:00+03:00","2026-12-01T12:00:00+03:00")]
    [InlineData("machineWindows.csv","2026-12-01T06:00:00+03:00","2026-12-01T06:00:00")]
    [InlineData("maintenance.csv","2026-12-31","2026-11-30")]
    [InlineData("alternatives.csv","4,EUR,2026-12-01","3,EUR,2026-12-01")]
    [InlineData("alternatives.csv","4,EUR,2026-12-01",",EUR,2026-12-01")]
    [InlineData("alternatives.csv","3,1","3,")]
    [InlineData("readings.csv","14,mm/s","14,g")]
    [InlineData("readings.csv","VIB,2026-12-01T06:00:00","other,2026-12-01T06:00:00")]
    [InlineData("readings.csv","T04:00:00","T02:00:00")]
    public void InvalidScheduleRowsRefuseImport(string file, string original, string invalid)
    {
        string manifest = Save(Manifest("schedule"));
        Edit(file, original, invalid);
        Assert.Throws<StudyException>(() => ScheduleErpImport.Import(manifest));
    }

    [Fact]
    public async Task RawPinsAndIndependentReplayRejectChangesEvenWhenNumbersAreIdentical()
    {
        var plan = Save(Manifest("planning"), "unpinned-plan.json");
        var schedule = Save(Manifest("schedule"), "unpinned-schedule.json");
        var a = PathOf("plan.proof"); var b = PathOf("schedule.proof");
        await Run(0, "study","solve-erp",plan,"--goal","min-net-cost","--evidence",a);
        await Run(0, "study","schedule-solve",schedule,"--erp","--evidence",b);
        File.AppendAllText(PathOf("orders.csv"), Environment.NewLine);
        File.AppendAllText(PathOf("workers.csv"), Environment.NewLine);
        await Run(4, "study","verify-erp",plan,"--evidence",a);
        await Run(4, "study","schedule-verify",schedule,"--erp","--evidence",b);
        Assert.Throws<StudyException>(() => ErpImport.Import(PathOf("planning-csv.json")));
        Assert.Throws<StudyException>(() => ScheduleErpImport.Import(PathOf("schedule-csv.json")));
        var pins = Manifest("schedule");
        pins["expectedFiles"] = new JsonArray();
        Assert.Throws<StudyException>(() => ScheduleErpImport.Import(Save(pins)));
        Assert.Throws<OperationCanceledException>(() => ScheduleErpImport.Import(schedule, new(true)));
        Assert.Throws<OperationCanceledException>(() => ErpImport.Import(plan, new(true)));
    }

    [Fact]
    public void EmptyAndDoublyMappedRequiredHeadersCannotPassAsAnEmptyDataset()
    {
        var m = Manifest("planning");
        var entry = m["tables"]!.AsArray().Single(n => n!["kind"]!.GetValue<string>() == "metricRates")!;
        entry["columns"]!.AsObject().Remove("rate");
        File.WriteAllText(PathOf("metricRates.csv"), "Measure,Operation,Factor,From,Through\n");
        Assert.Throws<StudyException>(() => ErpImport.Import(Save(m)));
        entry["columns"]!["rate"] = "Factor";
        entry["constants"] = new JsonObject { ["rate"] = "0" };
        Assert.Throws<StudyException>(() => ErpImport.Import(Save(m)));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExcelCalendarOriginAndFractionalSecondsAreExact(bool calendar1904)
    {
        var map = Manifest("schedule");
        var windows = map["tables"]!.AsArray().Single(n => n!["kind"]!.GetValue<string>() == "machineWindows")!;
        windows["file"] = "clock.xlsx";
        windows["sheet"] = "Calendar";
        windows["clockFormat"] = "excel-utc";
        var day = new DateOnly(2026,12,1);
        int serial = calendar1904 ? day.DayNumber - new DateOnly(1904,1,1).DayNumber
            : day.DayNumber - new DateOnly(1899,12,30).DayNumber;
        void Workbook(string start)
        {
            using var doc = SpreadsheetDocument.Create(PathOf("clock.xlsx"), SpreadsheetDocumentType.Workbook);
            var book = doc.AddWorkbookPart();
            book.Workbook = new Workbook(new WorkbookProperties { Date1904 = calendar1904 });
            var sheet = book.AddNewPart<WorksheetPart>();
            Cell Txt(string s) => new() { DataType = CellValues.InlineString, InlineString = new InlineString(new Text(s)) };
            var values = new SheetData(new Row(Txt("Asset"), Txt("AvailableFrom"), Txt("AvailableTo")),
                new Row(Txt("press"), new Cell { CellValue = new CellValue(start) },
                    new Cell { CellValue = new CellValue(serial.ToString(CultureInfo.InvariantCulture) + ".625") }));
            sheet.Worksheet = new Worksheet(values);
            book.Workbook.Append(new Sheets(new Sheet { Id = book.GetIdOfPart(sheet), SheetId = 1, Name = "Calendar" }));
        }
        string m = Save(map);
        Workbook(serial.ToString(CultureInfo.InvariantCulture) + ".125");
        var data = AdmittedSchedule.Read(ScheduleErpImport.Import(m));
        Assert.Equal(new Window(0,43200), Assert.Single(data.Original.Machines[0].Available));
        Workbook(serial.ToString(CultureInfo.InvariantCulture) + ".1250001");
        Assert.Throws<StudyException>(() => ScheduleErpImport.Import(m));
        if (!calendar1904)
        {
            Workbook("60.5");
            Assert.Throws<StudyException>(() => ScheduleErpImport.Import(m));
        }
    }

    [Fact]
    public async Task S10ReopensTheOriginalPinnedWorkbookAndRefusesAChangedSource()
    {
        string map = PathOf("planning-xlsx.json"), db = PathOf("evidence.db"), proof = PathOf("net.proof");
        await Run(0, "study","solve-erp",map,"--goal","min-net-cost","--evidence",proof);
        var result = await Run(0, "study","archive",map,"--erp","--evidence",proof,"--database",db,
            "--tenant","demo","--run-id","mapped","--format","json");
        using var outer = JsonDocument.Parse(result);
        using var details = JsonDocument.Parse(outer.RootElement.GetProperty("payload").GetProperty("fields").GetProperty("details").GetString()!);
        string id = details.RootElement.GetProperty("key").GetProperty("evidenceId").GetString()!;
        string[] replay = ["study","replay",map,"--erp","--database",db,"--tenant","demo","--run-id","mapped","--evidence-id",id];
        Assert.Contains("ProvenOptimal", await Run(0, replay));
        using (var dbk = SpreadsheetDocument.Open(PathOf("plant.xlsx"), true))
        {
            dbk.PackageProperties.Title = "Metadata changed";
        }
        await Run(4, replay);
    }

    [Fact]
    public void OrdersOnlyLegacyExportPreservesItsOriginalCanonicalBytes()
    {
        var bytes = ErpImport.Import(Path.Combine(IndustrialPlanningTests.Samples, "erp", "mapping.json"));
        Assert.Equal("b2af5c418f6bc38dd785b187e65728ebf8e237a11827645edbe1299d23f23616", StudyWire.Hash(bytes));
        var study = IndustrialStudy.Read(bytes);
        Assert.False(study.Readiness.CanPlan);
        Assert.Equal(Q.Of(50351,4), Assert.Single(study.Readiness.Demand).Quantity);
    }

    public void Dispose() => dir.Delete(true);
    [Fact]
    public void MappedFefoPriorityAndQualityAreSourceBound()
    {
        var doc=Manifest("planning");
        var orders=doc["tables"]!.AsArray().Single(x=>x!["kind"]!.GetValue<string>()=="orders")!;
        var lots=doc["tables"]!.AsArray().Single(x=>x!["kind"]!.GetValue<string>()=="lots")!;
        orders["columns"]!["fefoPriority"]="Priority";
        lots["columns"]!["qualityStatus"]="Quality";
        File.WriteAllLines(PathOf("orders.csv"),File.ReadAllLines(PathOf("orders.csv")).Select((l,i)=>l+(i==0?",Priority":i==1?",1":",2")));
        File.WriteAllLines(PathOf("lots.csv"),File.ReadAllLines(PathOf("lots.csv")).Select((l,i)=>l+(i==0?",Quality":",released")));
        var manifest=Save(doc);
        var raw=ErpImport.Import(manifest);var data=StudyWire.Decode<StudyData>(raw);
        Assert.Equal(Q.Of(2),data.Orders.Single(o=>o.Id=="O-A").FefoPriority);
        Assert.All(data.Lots!,l=>Assert.Equal("released",l.QualityStatus));
        var s=IndustrialStudy.Read(raw);var r=StudySolver.Solve(s,"min-fefo");
        Assert.Equal("ProvenOptimal",r.Status);// Exhaustive original-unit oracle: 36 units total, 12 fixed to A.
        // Quality cap B<=22; emissions 3*A+B<=72; procurement caps A<=20,B<=24.
        var oracle=Enumerable.Range(0,25).Where(b=>b<=22&&36-b>=12&&36-b<=20&&3*(36-b)+b<=72)
            .Select(b=>12*2*5+(24-b)*5+b*2).Min();
        Assert.Equal(174,oracle);Assert.Equal(Q.Of(oracle),r.Result!.Objective);
        Assert.Equal(r.Result.Objective,StudyVerifier.Verify(s,r.Evidence!).LowerBound);
        Edit("lots.csv","2026-12-03,released","2026-12-03,quarantined");
        Assert.Throws<StudyException>(()=>ErpImport.Import(manifest));
    }
}
