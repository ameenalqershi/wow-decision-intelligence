using WowDi.Research.Families;
using Xunit;

namespace WowDi.Research.Families.Tests;

/// <summary>Phase-6 survivor analysis (verifier and data paths). Every test isolates ONE cause, so a mutant that
/// removes that check cannot hide behind another violation.</summary>
public sealed class VerifierMutationTests
{
    // depot (0,0); customers on a line: 1 at x=3 (dist 30), 2 at x=6, 3 at x=0,y=4 (dist 40). Times x10 like Solomon.
    private static Vrptw Line(long svc,long due1=1000,long due0=10_000,int cap=100)=>new()
    {
        Name="line",Vehicles=3,Capacity=cap,X=[0,3,6,0],Y=[0,0,0,4],Demand=[0,1,1,1],
        Ready=[0,0,0,0],Due=[due0,due1,1000,1000],Service=[0,svc,svc,svc]
    };

    [Fact]
    public void ServiceTimeDelaysTheNextCustomer()
    {
        // route 1 -> 2: arrive at 1 at 30, serve 50, travel 30 -> start at 2 at 110 (not 60)
        var p=Line(50,due1:1000);var ok=VrptwVerifier.Check(p,[[1,2],[3]]);Assert.True(ok.Valid,ok.Detail);
        var tight=new Vrptw{Name="t",Vehicles=3,Capacity=100,X=p.X,Y=p.Y,Demand=p.Demand,Ready=p.Ready,Due=[10_000,1000,100,1000],Service=p.Service};
        Assert.False(VrptwVerifier.Check(tight,[[1,2],[3]]).Valid);           // 110 > due 100: only the service time makes it late
        var noSvc=new Vrptw{Name="n",Vehicles=3,Capacity=100,X=p.X,Y=p.Y,Demand=p.Demand,Ready=p.Ready,Due=[10_000,1000,100,1000],Service=[0,0,0,0]};
        Assert.True(VrptwVerifier.Check(noSvc,[[1,2],[3]]).Valid);             // same route without service: on time (60)
    }

    [Fact]
    public void ReturnToDepotIncludesServiceAndRespectsTheExactDueTime()
    {
        // route [3]: arrive 40, serve 20, return 40 -> back at 100
        var p=new Vrptw{Name="r",Vehicles=1,Capacity=10,X=[0,0],Y=[0,4],Demand=[0,1],Ready=[0,0],Due=[100,1000],Service=[0,20]};
        Assert.True(VrptwVerifier.Check(p,[[1]]).Valid);                                  // exactly at the due time: allowed
        var early=new Vrptw{Name="r2",Vehicles=1,Capacity=10,X=p.X,Y=p.Y,Demand=p.Demand,Ready=p.Ready,Due=[99,1000],Service=[0,20]};
        Assert.False(VrptwVerifier.Check(early,[[1]]).Valid);                             // one unit late because of service
        var noSvc=new Vrptw{Name="r3",Vehicles=1,Capacity=10,X=p.X,Y=p.Y,Demand=p.Demand,Ready=p.Ready,Due=[80,1000],Service=[0,0]};
        Assert.True(VrptwVerifier.Check(noSvc,[[1]]).Valid);
        Assert.Equal(80,VrptwVerifier.Check(noSvc,[[1]]).Distance);
    }

    [Fact]
    public void DepotOrOutOfRangeIdsAreRejectedOnTheirOwn()
    {
        var p=Line(0);
        Assert.True(VrptwVerifier.Check(p,[[1,2],[3]]).Valid);
        Assert.False(VrptwVerifier.Check(p,[[0,1,2],[3]]).Valid);          // depot inside a route (everything else valid)
        Assert.False(VrptwVerifier.Check(p,[[1,2],[3,4]]).Valid);           // id == Nodes
        Assert.False(VrptwVerifier.Check(p,[[1,2],[3,-1]]).Valid);
        Assert.False(VrptwVerifier.Check(p,[[1,2,2],[3]]).Valid);           // repeated customer
        Assert.Equal(3,VrptwVerifier.Check(p,[[1],[2],[3]]).Routes);
        Assert.False(VrptwVerifier.Check(Line(0,cap:1),[[1,2],[3]]).Valid); // load 2 > capacity 1
    }

    [Fact]
    public void IntegerSquareRootIsExactBeyondDoublePrecision()
    {
        foreach(long r in new long[]{94_906_265,94_906_266,94_906_267,1L<<31,3_037_000_499})
        {
            var v=r*r;Assert.Equal(r,Vrptw.ISqrt(v));Assert.Equal(r-1,Vrptw.ISqrt(v-1));Assert.Equal(r,Vrptw.ISqrt(v+1));
        }
        Assert.Throws<ArgumentOutOfRangeException>(()=>Vrptw.ISqrt(-1));
    }

    [Fact]
    public void SolomonParserReadsTheFormatAndRejectsBrokenFiles()
    {
        var dir=Path.Combine(Path.GetTempPath(),"wowdi-sol-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(dir);
        try
        {
            string F(string body){var f=Path.Combine(dir,Guid.NewGuid().ToString("N")+".txt");File.WriteAllText(f,body);return f;}
            const string head="T1\n\nVEHICLE\nNUMBER     CAPACITY\n  3         50\n\nCUSTOMER\nCUST NO.   XCOORD.   YCOORD.    DEMAND   READY TIME   DUE DATE   SERVICE TIME\n\n";
            var p=Vrptw.ParseSolomon(F(head+"    0  0  0  0  0  500  0\n    1  3  4  7  10  200  10\n    2  6  8  5  0  300  5\n"));
            Assert.Equal("T1",p.Name);Assert.Equal(3,p.Vehicles);Assert.Equal(50,p.Capacity);Assert.Equal(3,p.Nodes);
            Assert.Equal(50,p.D[0,1]);Assert.Equal(100L,p.Ready[1]);Assert.Equal(2000L,p.Due[1]);Assert.Equal(100L,p.Service[1]);Assert.Equal(5,p.Demand[2]);
            var sub=Vrptw.ParseSolomon(F(head+"    0  0  0  0  0  500  0\n    1  3  4  7  10  200  10\n    2  6  8  5  0  300  5\n"),1);
            Assert.Equal(2,sub.Nodes);Assert.Equal("T1-1",sub.Name);
            Assert.Throws<FormatException>(()=>Vrptw.ParseSolomon(F(head+"    1  3  4  7  10  200  10\n")));             // no depot
            Assert.Throws<FormatException>(()=>Vrptw.ParseSolomon(F(head+"    0  0  0  0  0  500  0\n    2  6  8  5  0  300  5\n")));   // gap in ids
            Assert.Throws<FormatException>(()=>Vrptw.ParseSolomon(F(head)));                                              // no rows
        }
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void TaillardGeneratorAndBoundsReproducePublishedData()
    {
        var f=FlowShop.Taillard("ta001",20,5,873654221);
        Assert.Equal(new[]{54,83,15,71,77,36,53,38,27,87,76,91,14,29,12,77,32,87,68,94},f.P[0]);   // ta001, machine 1 (published)
        Assert.Equal(1232,FlowShopVerifier.TaillardBound(f));Assert.Equal(1278,FlowShopVerifier.TwoMachineBound(f));
        Assert.Equal(1278,FlowShopVerifier.LowerBound(f));                                        // the max of both, not the min
        var j=JobShop.Taillard("ta01",15,15,840612802,398197754);
        Assert.Equal(new[]{94,66,10,53,26,15,65,82,10,27,93,92,96,70,83},j.Dur[0]);
        Assert.Equal(new[]{6,12,4,7,3,2,10,11,8,14,9,13,5,0,1},j.Route[0]);
    }

    [Fact]
    public void ZeroObjectiveWithEqualBoundHasZeroGap()
    {
        var o=Outcome.Classify("f","i","s",true,true,0,0,1,null,null,"");
        Assert.Equal(Evidence.ProvenOptimal,o.Evidence);Assert.Equal(0.0,o.GapPercent);
    }

    [Fact]
    public void A_bound_above_the_verified_objective_is_reported_with_both_values()
    {
        var ex=Assert.Throws<InvalidOperationException>(()=>Outcome.Classify("f","i","s",true,true,10,11,1,null,null,""));
        Assert.Equal("bound 11 above verified objective 10: bound or verifier is wrong",ex.Message);
    }
}

public sealed class VrptwBoundRobustnessTests
{
    [Fact]
    public void SolomonC105DoesNotCrashAndAnyBoundIsChecked()
    {
        var f="/root/wow-di-bench/dl-solomon/x/In/c105.txt";
        if(!File.Exists(f))return;   // data not committed; runs where the SINTEF set is present
        var p=Vrptw.ParseSolomon(f);
        var r=VrptwBound.Solve(p,[],TimeSpan.FromSeconds(60));
        if(r.Cert is {} c)Assert.True(VrptwBoundChecker.Check(p,c,TimeSpan.FromSeconds(120)).Valid);
        Assert.False(string.IsNullOrEmpty(r.Stop));
    }
}
