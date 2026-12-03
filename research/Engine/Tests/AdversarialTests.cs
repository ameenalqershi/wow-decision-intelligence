using System.Text;
using System.Text.Json;
using ScaleBench;
using WowDi.Research.Decomposition;
using WowDi.Research.Engine;
using WowDi.Research.Families;
using WowDi.Research.Sparse;
using Xunit;

namespace WowDi.Research.Engine.Tests;

/// <summary>Defensive tests: forged, truncated, contradictory or rounded results and certificates must be rejected; a
/// misbehaving component must never turn into an accepted decision or crash the engine.</summary>
public sealed class AdversarialTests
{
    // min x0 + 2 x1, x0 + x1 >= 1 (R0), x1 <= 1 (bound), x integer -> optimum 1 at (1,0)
    private static (SparseModel M,string[] Names) Model()
    {
        var b=new SparseBuilder("adv",false);b.AddColumn(0,null,true,1);b.AddColumn(0,1,true,2);b.AddRow([0,1],[Q.One,Q.One],1,null);
        return (b.Build(),["C0","C1"]);
    }
    // normalised: a Windows checkout turns the literal's line endings into CRLF
    private static readonly string Good=GoodRaw.Replace("\r\n","\n");
    private const string GoodRaw="""
VER 1.0
VAR 2
C0
C1
INT 2
0 1
OBJ min
2 0 1 1 2
CON 3 0
R0 G 1 2 0 1 1 1
B0 G 0 1 0 1
B1 L 1 1 1 1
B2 G 0 1 1 1
RTP range 1 1
SOL 1
s 1 0 1
DER 0
""";

    private static ViprCrossCheck.Report X(string text){var (m,n)=Model();return ViprCrossCheck.Check(m,n,new StringReader(text));}

    [Fact]
    public void CertificateOfTheExactModelIsAccepted()
    {
        var r=X(Good.Replace("CON 3 0\nR0 G 1 2 0 1 1 1\nB0 G 0 1 0 1\nB1 L 1 1 1 1\nB2 G 0 1 1 1","CON 4 0\nR0 G 1 2 0 1 1 1\nB0 G 0 1 0 1\nB1 L 1 1 1 1\nB2 G 0 1 1 1"));
        Assert.True(r.Matches,r.Detail);Assert.True(r.SolutionsExactFeasible);Assert.Equal(Q.One,r.BestSolutionValue);
    }

    [Theory]
    [InlineData("deleted constraint","R0 G 1 2 0 1 1 1\n","")]
    [InlineData("weakened right-hand side","R0 G 1 2 0 1 1 1","R0 G 0 2 0 1 1 1")]
    [InlineData("changed coefficient","R0 G 1 2 0 1 1 1","R0 G 1 2 0 1 1 2")]
    [InlineData("unsafely rounded coefficient","R0 G 1 2 0 1 1 1","R0 G 1 2 0 1 1 0.9999999999")]
    [InlineData("objective sense flipped","OBJ min","OBJ max")]
    [InlineData("objective coefficient changed","2 0 1 1 2","2 0 1 1 3")]
    [InlineData("integrality dropped","INT 2\n0 1","INT 1\n0")]
    [InlineData("unknown variable","C1\nINT","C9\nINT")]
    [InlineData("extra constraint","B2 G 0 1 1 1","B2 G 0 1 1 1\nB3 L 0 1 0 1")]
    [InlineData("truncated","SOL 1\ns 1 0 1\nDER 0","")]
    public void TamperedCertificatesAreRejected(string name,string from,string to)
    {
        var text=Good.Replace("CON 3 0\nR0 G 1 2 0 1 1 1\nB0 G 0 1 0 1\nB1 L 1 1 1 1\nB2 G 0 1 1 1","CON 4 0\nR0 G 1 2 0 1 1 1\nB0 G 0 1 0 1\nB1 L 1 1 1 1\nB2 G 0 1 1 1");
        Assert.Contains(from,text);
        var r=X(text.Replace(from,to));
        Assert.False(r.Matches&&r.SolutionsExactFeasible&&r.ProvenLower==Q.One&&r.ProvenUpper==Q.One,name+": "+r.Detail);
    }

    [Fact]
    public void EquivalentNegatedObjectiveIsAcceptedOnlyWhenExactlyNegated()
    {
        var text=Good.Replace("CON 3 0\nR0 G 1 2 0 1 1 1\nB0 G 0 1 0 1\nB1 L 1 1 1 1\nB2 G 0 1 1 1","CON 4 0\nR0 G 1 2 0 1 1 1\nB0 G 0 1 0 1\nB1 L 1 1 1 1\nB2 G 0 1 1 1");
        // min x0+2x1 stated as max -x0-2x1 with range [-1,-1] -> proves min = 1
        var neg=X(text.Replace("OBJ min\n2 0 1 1 2","OBJ max\n2 0 -1 1 -2").Replace("RTP range 1 1","RTP range -1 -1"));
        Assert.True(neg.Matches,neg.Detail);Assert.Equal(Q.One,neg.ProvenLower);Assert.Equal(Q.One,neg.ProvenUpper);
        var half=X(text.Replace("OBJ min\n2 0 1 1 2","OBJ max\n2 0 -1 1 2"));                      // only one coefficient negated
        Assert.False(half.Matches);
    }

    [Fact]
    public void ForgedSolutionInsideAValidCertificateIsNotAccepted()
    {
        var text=Good.Replace("CON 3 0\nR0 G 1 2 0 1 1 1\nB0 G 0 1 0 1\nB1 L 1 1 1 1\nB2 G 0 1 1 1","CON 4 0\nR0 G 1 2 0 1 1 1\nB0 G 0 1 0 1\nB1 L 1 1 1 1\nB2 G 0 1 1 1");
        var r=X(text.Replace("s 1 0 1","s 0"));          // empty assignment: x=0 violates R0
        Assert.True(r.Matches);Assert.False(r.SolutionsExactFeasible);
        var h=X(text.Replace("s 1 0 1","s 1 0 1/2"));    // fractional value for an integer variable
        Assert.False(h.SolutionsExactFeasible);
    }

    // ---------------------------------------------------------------- engine-level: misbehaving components
    private sealed class Liar(string family,FamilyRun run):IFamilyHandler
    {
        public string Family=>family;
        public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref WowDi.Research.Engine.Timer t)=>run;
    }
    private static DecisionResult Ask(IFamilyHandler h)
    {
        var dir=Path.Combine(Path.GetTempPath(),"wowdi-adv-"+Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var req=new DecisionRequest("wowdi.engine.request/1","adv",h.Family,new(),JsonSerializer.SerializeToElement(new{}));
            return new StandaloneEngine(dir,[h]).Decide(JsonSerializer.SerializeToUtf8Bytes(req,Json.Options));
        }
        finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }

    [Fact]
    public void ImpossibleBoundIsRejectedNotReported()
    {
        var r=Ask(new Liar("liar-bound",new(true,[],false,"x",true,true,100,150,"forged",null,null,"")));
        Assert.Equal(Verdict.Invalid,r.Verdict);Assert.Null(r.Bound);Assert.False(r.MeetsRequiredEvidence);
    }

    [Fact]
    public void UnverifiedOrMissingResultsNeverBecomeRecommendations()
    {
        var bad=Ask(new Liar("liar-invalid",new(true,[],false,"x",true,false,42,null,null,null,null,"failed exact check")));
        Assert.Equal(Verdict.Invalid,bad.Verdict);Assert.Null(bad.Objective);Assert.False(bad.MeetsRequiredEvidence);
        var none=Ask(new Liar("liar-none",new(true,[],false,"x",false,false,0,null,null,null,null,"timeout")));
        Assert.Equal(Verdict.NoSolutionWithinResources,none.Verdict);Assert.Contains("not a proof of infeasibility",none.Recommendation);
        var eq=Ask(new Liar("liar-eq",new(true,[],false,"x",true,true,100,100,"m",null,null,"")));
        Assert.Equal(Verdict.ProvenOptimal,eq.Verdict);Assert.True(eq.RequiresHumanReview);
    }

    [Fact]
    public void CrashingComponentDoesNotCrashTheEngine()
    {
        var r=Ask(new Thrower());
        Assert.Equal(Verdict.NoSolutionWithinResources,r.Verdict);Assert.Contains("engine failure",r.Recommendation);
    }
    private sealed class Thrower:IFamilyHandler
    {
        public string Family=>"thrower";
        public FamilyRun Run(JsonElement data,EnginePolicy pol,Selector sel,Action<string,string> artifact,ref WowDi.Research.Engine.Timer t)=>throw new InvalidDataException("corrupt engine output");
    }

    [Fact]
    public void MutatedFactoryRequestsAreRejectedOrVerifiedNeverCrash()
    {
        // fuzz: 40 random structural/value mutations of a valid request; every outcome must be a rejection with reasons
        // or a verified/abstained verdict, and the engine must not throw.
        var g=PlantV2.Generate(4,4,1,"base",false);var fd=FactoryIntake.FromPlant(g);
        var fdEl=JsonSerializer.SerializeToElement(fd,Json.Options);
        var baseJson=JsonSerializer.Serialize(new DecisionRequest("wowdi.engine.request/1","fz","factory",new(RequiredEvidence.ExactFeasible,2,1,512),fdEl,Manifests.Synthetic("factory",fdEl)),Json.Options);
        var r=new Random(11);int rejected=0,decided=0;
        var dir=Path.Combine(Path.GetTempPath(),"wowdi-fuzz-"+Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var engine=new StandaloneEngine(dir);
            for(int i=0;i<40;i++)
            {
                var s=new StringBuilder(baseJson);
                int k=r.Next(s.Length);
                switch(r.Next(4))
                {
                    case 0:s.Remove(k,Math.Min(1+r.Next(8),s.Length-k));break;                 // delete bytes
                    case 1:s.Insert(k,"-");break;                                                  // negate / corrupt
                    case 2:{var digits=Enumerable.Range(0,s.Length).Where(j=>char.IsDigit(s[j])).ToArray();if(digits.Length>0)s[digits[r.Next(digits.Length)]]='9';break;}
                    default:s.Replace("\"actual\"","\"rumour\"");break;
                }
                var res=engine.Decide(Encoding.UTF8.GetBytes(s.ToString()));
                if(!res.InputAccepted){Assert.NotEmpty(res.Rejections);Assert.Null(res.Objective);rejected++;}
                else{Assert.True(res.Verdict is Verdict.ExactFeasible or Verdict.CertifiedGap or Verdict.ProvenOptimal or Verdict.NoSolutionWithinResources or Verdict.OutOfScope,res.Verdict.ToString());decided++;}
            }
        }
        finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        Assert.Equal(40,rejected+decided);Assert.True(rejected>0);
    }
}
