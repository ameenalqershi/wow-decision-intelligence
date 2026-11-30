using WowDi.IndustrialPlanning;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;
public sealed class IndustrialLotTests
{
    private static readonly DateOnly D=new(2026,12,1),Next=D.AddDays(1);
    private static StudyData Model()=>new("wowdi.industrial-planning/1","t","lot-study","r1",[new("O","part","ea",Next,3)],"USD",
        new([
            new("old","opening",D,3,[new("part","ea",D,1,Lot:"L1")],Minimum:3,Costs:[]),
            new("discard","disposal",D,3,[new("part","ea",D,-1,Lot:"L1")],Costs:new(){{"waste",1}}),
            new("fresh","purchase",D,5,[new("part","ea",Next,1,Lot:"L2")],Costs:new(){{"raw",2}}),
            new("release","release-lot",Next,5,[new("part","ea",Next,-1,Lot:"L2"),new("part","ea",Next,1)],Costs:[])
        ]),Lots:[new("L1","part","ea",D,D),new("L2","part","ea",Next,Next.AddDays(2))]);
    private static IndustrialStudy Read(StudyData d)=>IndustrialStudy.Read(StudyWire.Encode(d));
    [Fact]
    public void ExpiredStockCannotServeLaterOrderAndLotReportPreservesIdentity()
    {
        var study=Read(Model());var run=StudySolver.Solve(study);
        Assert.Equal("ProvenOptimal",run.Status);Assert.Equal(Q.Of(9),run.Result!.Objective);
        var report=StudyReport.Build(study,run.Evidence!);
        Assert.Equal(Q.Of(3),report.Activities!.Single(x=>x.Id=="discard").Quantity);
        Assert.Equal(Q.Of(3),report.Activities!.Single(x=>x.Id=="fresh").Quantity);
        Assert.Contains(report.Activities!.Single(x=>x.Id=="release").Flows,f=>f.Lot=="L2"&&f.Quantity==Q.Of(-3));
        Assert.Equal(2,report.Lots!.Length);
        var revised=Model() with{RevisionId="r2",Lots=[new("L1","part","ea",D,D),new("L2","part","ea",Next,Next)]};
        Assert.Throws<StudyException>(()=>StudyVerifier.Verify(Read(revised),run.Evidence!));
    }
    [Fact]
    public void RejectExpiredUseUntrackedSupplyAndRelabelledMovement()
    {
        var d=Model();var a=d.Planning!.Activities;
        foreach(var invalid in new[]{
            new Activity("expired","release-lot",Next,3,[new("part","ea",Next,-1,Lot:"L1"),new("part","ea",Next,1)],Costs:[]),
            new Activity("bypass","purchase",D,3,[new("part","ea",Next,1)],Costs:[]),
            new Activity("relabel","carry",D,3,[new("part","ea",D,-1,Lot:"L1"),new("part","ea",Next,1,Lot:"L2")],Costs:[]),
            new Activity("wrong-quantity","release-lot",Next,3,[new("part","ea",Next,-1,Lot:"L2"),new("part","ea",Next,2)],Costs:[])})
            Assert.Throws<StudyException>(()=>Read(d with{Planning=new([..a,invalid])}));
        var impossible=Read(d with{Planning=new([a[0],a[1]])});
        Assert.Equal("ProvenInfeasible",StudySolver.Solve(impossible).Status);
    }
    [Fact]
    public void LotExpiryAndQuantitySurviveErpMapping()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            string P(string n)=>Path.Combine(dir.FullName,n);
            File.WriteAllText(P("orders.csv"),"id,item,unit,day,quantity\nO,part,ea,2026-12-02,3\n");
            File.WriteAllText(P("activities.csv"),"id,kind,day,maximum,costsKnown\nbuy,purchase,2026-12-01,3,true\nrelease,release-lot,2026-12-02,3,true\n");
            File.WriteAllText(P("flows.csv"),"activity,item,unit,day,amount,lot\nbuy,part,ea,2026-12-02,1,L2\nrelease,part,ea,2026-12-02,-1,L2\nrelease,part,ea,2026-12-02,1,\n");
            File.WriteAllText(P("lots.csv"),"id,item,unit,availableFrom,expiresOn\nL2,part,ea,2026-12-02,2026-12-03\n");
            CsvTable Table(string name,string fields)=>new(name,name+".csv",fields.Split(',').ToDictionary(x=>x,x=>x));
            var m=new CsvManifest("wowdi.industrial-erp/1","t","lot-erp","r",
                [Table("orders","id,item,unit,day,quantity"),Table("activities","id,kind,day,maximum,costsKnown"),Table("flows","activity,item,unit,day,amount,lot"),Table("lots","id,item,unit,availableFrom,expiresOn")],"USD");
            File.WriteAllBytes(P("map.json"),StudyWire.Encode(m));
            var raw=ErpImport.Import(P("map.json"));var study=IndustrialStudy.Read(raw);var r=StudySolver.Solve(study);
            Assert.Equal("ProvenOptimal",r.Status);
            Assert.Equal(new DateOnly(2026,12,3),StudyReport.Build(study,r.Evidence!).Lots!.Single().ExpiresOn);
            File.WriteAllText(P("lots.csv"),File.ReadAllText(P("lots.csv")).Replace("2026-12-03","2026-12-02"));
            Assert.Throws<StudyException>(()=>StudyVerifier.Verify(IndustrialStudy.Read(ErpImport.Import(P("map.json"))),r.Evidence!));
        }
        finally{dir.Delete(true);}
    }
}
