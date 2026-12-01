using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Cli.Tests;
public sealed class IndustrialWorkbookQualificationTests
{
    [Theory]
    [InlineData(false,"46328")]
    [InlineData(true,"44866")]
    public void MultiSheetWorkbookPreservesCalendarIdentityAndExactEconomics(bool calendar,string serial)
    {
        var dir=Directory.CreateTempSubdirectory("wowdi-industrial-workbook-");
        try
        {
            string file=Path.Combine(dir.FullName,"plant.xlsx");
            using(var book=SpreadsheetDocument.Create(file,SpreadsheetDocumentType.Workbook))
            {
                var wb=book.AddWorkbookPart();
                wb.Workbook=new Workbook(new WorkbookProperties{Date1904=calendar});
                var sheets=wb.Workbook.AppendChild(new Sheets());uint count=0;
                void Add(string name,string[] header,string[] cells,int numericDate=-1)
                {
                    var ws=wb.AddNewPart<WorksheetPart>();var data=new SheetData();ws.Worksheet=new Worksheet(data);
                    Cell TextCell(string text)=>new(){DataType=CellValues.InlineString,InlineString=new InlineString(new Text(text))};
                    data.Append(new Row(header.Select(TextCell)));
                    data.Append(new Row(cells.Select((v,i)=>i==numericDate?new Cell{CellValue=new CellValue(v)}:TextCell(v))));
                    sheets.Append(new Sheet{Id=wb.GetIdOfPart(ws),SheetId=++count,Name=name});
                }
                Add("طلبات",["Order","صنف","Due","Qty"],["O","part",serial,"2"],2);
                Add("Operations",["ID","Day","Max"],["buy",serial,"24"],1);
                Add("Flows",["ID","Item","Day","Qty"],["buy","part",serial,"1"],2);
                Add("Costs",["ID","Rate","Currency"],["buy","1","EUR"]);
            }
            var date=new DateOnly(2026,11,2);
            var tables=new CsvTable[]{
                new("orders","plant.xlsx",new(){["id"]="Order",["item"]="صنف",["day"]="Due",["quantity"]="Qty"},new(){["unit"]="carton"},DateFormat:"excel-serial",Sheet:"طلبات"),
                new("activities","plant.xlsx",new(){["id"]="ID",["day"]="Day",["maximum"]="Max"},new(){["kind"]="purchase"},DateFormat:"excel-serial",Sheet:"Operations"),
                new("flows","plant.xlsx",new(){["activity"]="ID",["item"]="Item",["day"]="Day",["amount"]="Qty"},new(){["unit"]="ea"},DateFormat:"excel-serial",Sheet:"Flows"),
                new("costs","plant.xlsx",new(){["activity"]="ID",["rate"]="Rate",["currency"]="Currency"},new(){["category"]="raw"},Sheet:"Costs")};
            var m=new CsvManifest("wowdi.industrial-erp/1","t","plant","r",tables,"USD",
                [new("part","carton","ea",12,date.AddDays(-7),null,"synthetic package rule")],
                [new("EUR","USD",Q.Of(3,2),date.AddDays(-7),null,"synthetic exchange rule")]);
            string map=Path.Combine(dir.FullName,"mapping.json");
            File.WriteAllBytes(map,StudyWire.Encode(m));
            byte[] raw=ErpImport.Import(map);
            var normalized=StudyWire.Decode<StudyData>(raw);
            Assert.Equal(date,normalized.Orders[0].Day);
            Assert.Single(normalized.ErpOrigin!.Files);
            Assert.Equal(StudyWire.Hash(File.ReadAllBytes(file)),normalized.ErpOrigin.Files[0].Sha256);
            var study=IndustrialStudy.Read(raw);var solved=StudySolver.Solve(study);
            Assert.Equal("ProvenOptimal",solved.Status);
            Assert.Equal(Q.Of(36),StudyVerifier.Verify(study,solved.Evidence!).Objective);
        }
        finally{dir.Delete(true);}
    }
    [Fact]
    public void NewLineAndShortShiftCompeteForTheSameCrew()
    {
        var sample=IndustrialPlanningTests.Samples;
        var original=IndustrialStudy.Read(StudyWire.ReadFile(Path.Combine(sample,"factory.json")));
        ScenarioPatch Read(string name)=>StudyWire.Decode<ScenarioPatch>(StudyWire.ReadFile(Path.Combine(sample,"scenarios",name+".json")));
        var a=Read("new-line");var b=Read("short-shift");
        var changed=IndustrialStudy.Read(StudyScenarios.Apply(original,a with{RevisionId="line-and-shift",Changes=[..a.Changes,..b.Changes]}));
        var run=StudySolver.Solve(changed);
        var report=StudyReport.Build(changed,run.Evidence!);
        Assert.Equal("ProvenOptimal",report.Verdict.Status);
        Assert.Equal(Q.Of(30),report.Verdict.ResourceUse!["resource|crew|2026-11-05"]);
        Assert.Equal(Q.Of(1114),report.Verdict.Objective);
        Assert.Equal(Q.Zero,report.RelativeGap);
        Assert.All(report.Resources!,r=>Assert.True(r.Remaining>=0));
        Assert.All(report.Budgets!,b=>Assert.True(b.Remaining>=0));
        Assert.Equal(Q.Of(4),report.Verdict.Delivered!["standard"]);
        Assert.Equal(report.Verdict.Objective,report.Verdict.CashSpend+report.Verdict.ShortfallPenalty);
        Assert.Equal(report.Verdict.Objective,report.Verdict.LowerBound);
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(original,run.Evidence!));
    }
}
