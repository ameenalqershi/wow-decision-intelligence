using Stopwatch = System.Diagnostics.Stopwatch;
using Process = System.Diagnostics.Process;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
using Xunit.Abstractions;
using static WowDi.Cli.Tests.IndustrialPlanningTests;

namespace WowDi.Cli.Tests;

public sealed class IndustrialImportAndScaleTests(ITestOutputHelper output)
{
    [Fact]
    public async Task CliImportsArabicErpAndReplaysTheFullStudy()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            async Task<string> Run(int expected,params string[] args)
            {
                using var stdout = new StringWriter(); using var stderr = new StringWriter();
                int exit = await CliApplication.RunAsync(args,stdout,stderr);
                Assert.True(exit == expected,stdout + " " + stderr);
                return stdout.ToString();
            }
            string path(string name) => Path.Combine(dir.FullName,name);
            string source = Path.Combine(Samples,"factory.json");
            await Run(0,"study","import-erp",Path.Combine(Samples,"erp","mapping.json"),"--output",path("small.json"));
            Assert.Contains("50351/4",await Run(0,"study","assess",path("small.json")));
            Assert.Contains("NeedsData",await Run(3,"study","solve",path("small.json"),"--evidence",path("none")));
            Assert.False(File.Exists(path("none")));
            await Run(0,"study","solve",source,"--evidence",path("before"));
            await Run(0,"study","scenario",source,"--changes",Path.Combine(Samples,"scenarios","new-line.json"),"--output",path("after.json"));
            await Run(0,"study","solve",path("after.json"),"--evidence",path("after"));
            Assert.Contains("ProvenOptimal",await Run(0,"study","verify",path("after.json"),"--evidence",path("after")));
            await Run(4,"study","verify",source,"--evidence",path("after"));
            Assert.Contains("-135/2",await Run(0,"study","compare",source,"--evidence",path("before"),"--revised",path("after.json"),"--revised-evidence",path("after")));
            await Run(5,"study","solve",source,"--evidence",path("before"));
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData(false,"61","1900-03-01")]
    [InlineData(true,"0","1904-01-01")]
    public void ExcelUsesDeclaredCalendarAndExactStoredValues(bool calendar,string serial,string expected)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var sheetPath=Path.Combine(dir.FullName,"input.xlsx");
            using (var doc = SpreadsheetDocument.Create(sheetPath,SpreadsheetDocumentType.Workbook))
            {
                var book = doc.AddWorkbookPart();
                book.Workbook = new Workbook(new WorkbookProperties { Date1904=calendar });
                var ws = book.AddNewPart<WorksheetPart>();
                var rows = new SheetData(); ws.Worksheet = new Worksheet(rows);
                Cell Txt(string s) => new() { DataType=CellValues.InlineString, InlineString=new InlineString(new Text(s)) };
                rows.Append(new Row(Txt("Order"),Txt("Product"),Txt("Due"),Txt("Qty")));
                rows.Append(new Row(Txt("A"),Txt("part"),new Cell { CellValue=new CellValue(serial) },
                    new Cell { CellValue=new CellValue("123456789012345.125") }));
                var sheets = book.Workbook.AppendChild(new Sheets());
                sheets.Append(new Sheet { Id=book.GetIdOfPart(ws),SheetId=1,Name="Export" });
            }
            var manifest = new CsvManifest("wowdi.industrial-erp/1","t","model","rev",
                [new("orders","input.xlsx",new(){["id"]="Order",["item"]="Product",["day"]="Due",["quantity"]="Qty"},
                    new(){["unit"]="kg"},DateFormat:"excel-serial",Sheet:"Export")]);
            var path = Path.Combine(dir.FullName,"mapping.json");
            File.WriteAllBytes(path,StudyWire.Encode(manifest));
            var data = StudyWire.Decode<StudyData>(ErpImport.Import(path));
            Assert.Equal(DateOnly.ParseExact(expected,"yyyy-MM-dd"),data.Orders[0].Day);
            Assert.Equal(Q.Of(987654312098761,8),data.Orders[0].Quantity);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void DifferentErpHeadersAndPartitionedTablesProduceTheSameVerifiedCost()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            void FileText(string name,string body) => File.WriteAllText(Path.Combine(dir.FullName,name),body);
            FileText("orders.csv","ID,Product,Date,Qty\n1,\"a,b\",2026-11-02,12.5\n");
            FileText("ops.csv","Op,Limit\nbuy,20\n");
            FileText("flows.csv","Parent,SKU\nbuy,\"a,b\"\n");
            FileText("rates.csv","Parent,Price\nbuy,0.8\n");
            var manifest = new CsvManifest("wowdi.industrial-erp/1","T","M","A",
                [new("costs","rates.csv",new(){["activity"]="Parent",["rate"]="Price"},new(){["category"]="raw"}),
                 new("flows","flows.csv",new(){["activity"]="Parent",["item"]="SKU"},new(){["amount"]="1",["unit"]="kg",["day"]="2026-11-02"}),
                 new("activities","ops.csv",new(){["id"]="Op",["maximum"]="Limit"},new(){["kind"]="purchase",["day"]="2026-11-02"}),
                 new("orders","orders.csv",new(){["id"]="ID",["item"]="Product",["day"]="Date",["quantity"]="Qty"},new(){["unit"]="kg"})],"USD");
            string path=Path.Combine(dir.FullName,"map.json");
            File.WriteAllBytes(path,StudyWire.Encode(manifest));
            var run=StudySolver.Solve(IndustrialStudy.Read(ErpImport.Import(path)));
            Assert.Equal("ProvenOptimal",run.Status); Assert.Equal(Q.Of(10),run.Result!.Objective!.Value);
            FileText("rates.csv","Parent,Price\nmissing,0.8\n");
            Assert.Throws<StudyException>(() => ErpImport.Import(path));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void DailyCoupledPlantConservesMaterialsAcrossAYear()
    {
        const int days=365;
        var orders=new List<Order>(); var caps=new List<Capacity>(); var acts=new List<Activity>();
        for (int i=0; i<days; i++)
        {
            var day=Day.AddDays(i);
            orders.Add(new("o"+i,"part","ea",day,1000,"dc"));
            caps.Add(new("line","h",day,1000)); caps.Add(new("crew","h",day,1020));
            acts.Add(new("raw"+i,"purchase",day,2200,[new("steel","kg",day,1)],Costs:new(){["raw"]=2}));
            acts.Add(new("press"+i,"production",day,1100,[new("steel","kg",day,-2),new("part","ea",day,1)],
                Integer:true,Uses:[new("line","h",day,1),new("crew","h",day,1)],Costs:new(){["processing"]=3}));
            acts.Add(new("ship"+i,"transfer",day,1200,[new("part","ea",day,-1),new("part","ea",day,1,"dc")],Costs:new(){["transport"]=1}));
            if (i<days-1) acts.Add(new("hold"+i,"carry",day,2200,[new("steel","kg",day,-1),new("steel","kg",day.AddDays(1),1)],Costs:new(){["holding"]=Q.Of(1,10)}));
        }
        Measure(new(StudyWire.Version,"T","annual-plant","A",orders.ToArray(),"USD",new(acts.ToArray(),caps.ToArray())),days*8000,"sparse-lp");
    }

    [Fact]
    public void LargeIndependentCatalogKeepsQuantitiesDatesAndExactPrices()
    {
        const int skus=60, days=365;
        var orders=new List<Order>(); var acts=new List<Activity>();
        for (int d=0;d<days;d++)
        for (int s=0;s<skus;s++)
        {
            string id=d+"-"+s, item="sku-"+s; var date=Day.AddDays(d);
            orders.Add(new(id,item,"kg",date,1_250_000));
            foreach (var (suffix,limit,cost) in new[]{("a",1_000_000,Q.Of(5,4)),("b",500_000,Q.Of(3,2)),("c",1_000_000,Q.Of(2))})
                acts.Add(new(id+suffix,"purchase",date,limit,[new(item,"kg",date,1)],Costs:new(){["raw"]=cost}));
        }
        Measure(new(StudyWire.Version,"T","annual-catalog","A",orders.ToArray(),"USD",new(acts.ToArray())),
            (long)skus*days*1_625_000,"independent-offers");
    }

    private void Measure(StudyData data,long expected,string method)
    {
        var bytes=StudyWire.Encode(data);
        var timer=Stopwatch.StartNew();
        var study=IndustrialStudy.Read(bytes);
        var run=StudySolver.Solve(study,seconds:60);
        Assert.Equal("ProvenOptimal",run.Status); Assert.Equal(method,run.Method);
        var encoded=StudyWire.Encode(run.Evidence!);
        var result=StudyVerifier.Verify(study,StudyWire.Decode<StudyEvidence>(encoded));
        Assert.Equal(Q.Of(expected),result.Objective!.Value); Assert.Equal(result.Objective,result.LowerBound);
        output.WriteLine($"model={data.ModelId} orders={data.Orders.Length} activities={data.Planning!.Activities.Length} bytes={bytes.Length} " +
            $"evidenceBytes={encoded.Length} admissionSolveReplayMs={timer.ElapsedMilliseconds} processPeakMiB={Process.GetCurrentProcess().PeakWorkingSet64/(1024*1024)}");
    }
}
