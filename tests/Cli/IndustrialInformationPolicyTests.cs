using WowDi.IndustrialPlanning;
using WowDi.JointPlanning;
using WowDi.PreciseScheduling;
using WowDi.Research.Sparse;
using Xunit;
namespace WowDi.Cli.Tests;

public sealed class IndustrialInformationPolicyTests
{
    private static JointPolicySource Fixture()=>StudyWire.Decode<JointPolicySource>(
        File.ReadAllBytes(Path.Combine(IndustrialPlanningTests.Samples,"..","IndustrialJoint","policy.json")));
    private static JointPolicyModel Read(JointPolicySource s)=>JointPolicyModel.Read(StudyWire.Encode(s));

    [Fact]
    public void DelayingAllCommitmentsUntilRevelationRecoversPerfectInformation()
    {
        var s=Fixture();
        var prior=JointPolicySolver.Solve(Read(s),30);
        Assert.Equal(Q.Of(15),prior.Verdict!.Objective);
        var revised=s with{DecisionStages=[1,1],Scenarios=s.Scenarios.Select(x=>x with{InformationPath=[x.Id]}).ToArray()};
        var m=Read(revised);var run=JointPolicySolver.Solve(m,30);var v=run.Verdict!;
        Assert.Equal("ProvenOptimal",run.Status);Assert.Equal(Q.Of(12),v.Objective);Assert.Equal(v.Objective,v.Bound);
        Assert.Equal(Q.Zero,v.InformationValue);Assert.Null(v.SharedMask);
        Assert.Equal(3,v.InformationDecisions!.Length);
        Assert.Equal(v.Objective,JointPolicyVerifier.Replay(m,run.Evidence!).Objective);
        // Revealing the same label is not perfect information.
        var hidden=revised with{Scenarios=revised.Scenarios.Select(x=>x with{InformationPath=["same"]}).ToArray()};
        Assert.Equal(Q.Of(15),JointPolicySolver.Solve(Read(hidden),30).Verdict!.Objective);
        Assert.Throws<StudyException>(()=>JointPolicyVerifier.Replay(Read(hidden),run.Evidence!));
    }

    [Theory]
    [InlineData("expected-cost")]
    [InlineData("worst-cost")]
    [InlineData("cvar-cost")]
    public void ExactInformationTreeMatchesIndependentCartesianMaskOracle(string goal)
    {
        var original=Fixture();
        var scenarios=new List<JointScenario>();
        for(int i=0;i<4;i++)
        {
            var x=original.Scenarios[i%2];var m=x.Model;
            string revision="information-"+i;
            m=m with{Planning=m.Planning with{RevisionId=revision},Scheduling=m.Scheduling with{RevisionId=revision}};
            // At stage 1 the groups cannot distinguish the final outcomes.
            scenarios.Add(new("s"+i,Q.Of(i+1,10),m,[i<2?"group-a":"group-b","final-"+i]));
        }
        var s=original with{Objective=goal,DecisionStages=[1,2],Confidence=goal=="cvar-cost"?Q.Of(7,10):null,Scenarios=scenarios.ToArray()};
        var model=Read(s);var result=JointPolicySolver.Solve(model,30);
        Assert.Equal("ProvenOptimal",result.Status);
        var proof=result.Evidence!;
        // Recompute each conditional cost from source witnesses. Then enumerate
        // complete vectors of scenario masks, independently of tree recursion.
        var costs=new Q?[s.Scenarios.Length,model.Count];
        for(int i=0;i<s.Scenarios.Length;i++)
        {
            var local=JointModel.Read(StudyWire.Encode(s.Scenarios[i].Model));
            for(int mask=0;mask<model.Count;mask++)
            {
                var (plan,schedule)=local.Subproblem(mask);
                var leaf=proof.Scenarios[i].Proof.Leaves[mask];
                var p=StudyVerifier.Verify(plan,leaf.Planning);
                if(p.Status=="ProvenInfeasible")continue;
                var v=ScheduleVerifier.Replay(schedule,leaf.Schedule!);
                if(v.Status=="ProvenInfeasible")continue;
                costs[i,mask]=p.Objective!.Value+local.Source.ScheduleCashScale*v.Objective![0];
            }
        }
        var masks=new int[scenarios.Count];Q? optimum=null;int feasible=0;
        void Walk(int i)
        {
            if(i<masks.Length){for(int m=0;m<model.Count;m++){masks[i]=m;Walk(i+1);}return;}
            for(int a=0;a<masks.Length;a++)
            {
                if(costs[a,masks[a]] is null)return;
                for(int b=0;b<a;b++)for(int bit=0;bit<s.DecisionStages!.Length;bit++)
                    if(s.Scenarios[a].InformationPath!.Take(s.DecisionStages[bit]).SequenceEqual(s.Scenarios[b].InformationPath!.Take(s.DecisionStages[bit]))&&
                        ((masks[a]^masks[b])&(1<<bit))!=0)return;
            }
            feasible++;var values=masks.Select((m,k)=>(Cost:costs[k,m]!.Value,P:s.Scenarios[k].Probability)).ToArray();
            Q value=0;
            if(goal=="expected-cost")value=values.Aggregate(Q.Zero,(a,b)=>a+b.Cost*b.P);
            else if(goal=="worst-cost")value=values.Max(x=>x.Cost);
            else
            {
                // Threshold formula independent of the replay's final sorted-tail calculation.
                Q alpha=s.Confidence!.Value;
                value=values.Min(t=>t.Cost+values.Aggregate(Q.Zero,(a,b)=>a+b.P*Q.Max(0,b.Cost-t.Cost))/(1-alpha));
            }
            if(optimum is null||value<optimum)optimum=value;
        }
        Walk(0);Assert.True(feasible>0);
        Assert.Equal(optimum,result.Verdict!.Objective);Assert.Equal(optimum,result.Verdict.Bound);
        Assert.Equal(optimum,JointPolicyVerifier.Replay(model,proof).Objective);
        Assert.Throws<StudyException>(()=>JointPolicyVerifier.Replay(Read(s with{DecisionStages=[0,2]}),proof));
    }

    [Fact]
    public void TailRiskCanSelectDifferentBatchesThanExpectedCost()
    {
        var original=Fixture();var template=original.Scenarios[1].Model;
        JointScenario Scenario(string id,Q p,long cost)
        {
            var m=template with{Planning=template.Planning with{RevisionId=id},
                Scheduling=template.Scheduling with{RevisionId=id,Jobs=template.Scheduling.Jobs.Select(j=>j.Kind=="production"?
                    j with{Alternatives=j.Alternatives.Select(a=>a with{Cost=cost}).ToArray()}:j).ToArray()}};
            return new(id,p,m);
        }
        var source=original with{Scenarios=[Scenario("common",Q.Of(9,10),0),Scenario("rare",Q.Of(1,10),40)]};
        var expected=JointPolicySolver.Solve(Read(source),30).Verdict!;
        Assert.Equal("ProvenOptimal",expected.Status);Assert.Equal(3,expected.SharedMask);
        Assert.Equal(Q.Of(13),expected.Objective);Assert.Equal(Q.Of(85),expected.WorstCost);
        var risk=source with{Objective="cvar-cost",Confidence=Q.Of(9,10)};
        var model=Read(risk);var r=JointPolicySolver.Solve(model,30);var tail=r.Verdict!;
        Assert.Equal("ProvenOptimal",r.Status);Assert.Equal(0,tail.SharedMask);
        Assert.Equal(Q.Of(21),tail.Objective);Assert.Equal(Q.Of(21),tail.ExpectedCost);
        Assert.Equal(tail.Objective,tail.ConditionalTailCost);
        Assert.Equal(tail.Objective,JointPolicyVerifier.Replay(model,r.Evidence!).Bound);
        Assert.Throws<StudyException>(()=>JointPolicyVerifier.Replay(Read(risk with{Confidence=Q.Of(8,10)}),r.Evidence!));
    }

    [Fact]
    public void ObservationHistoryDoesNotForgetEarlierDistinguishingInformation()
    {
        var source=Fixture();
        var staged=source with{DecisionStages=[3,3],Scenarios=source.Scenarios.Select(x=>x with{InformationPath=[x.Id,"same","same"]}).ToArray()};
        var model=Read(staged);var run=JointPolicySolver.Solve(model,30);
        Assert.Equal("ProvenOptimal",run.Status);Assert.Equal(Q.Of(12),run.Verdict!.Objective);
        Assert.Equal(7,run.Verdict.InformationDecisions!.Length);
        Assert.Equal(run.Verdict.Objective,JointPolicyVerifier.Replay(model,run.Evidence!).Bound);
    }

    [Fact]
    public void ConfidenceAndInformationPathsFailClosed()
    {
        var s=Fixture();
        Assert.Throws<StudyException>(()=>Read(s with{Objective="cvar-cost"}));
        Assert.Throws<StudyException>(()=>Read(s with{Objective="cvar-cost",Confidence=1}));
        Assert.Throws<StudyException>(()=>Read(s with{Confidence=Q.Of(1,2)}));
        Assert.Throws<StudyException>(()=>Read(s with{DecisionStages=[0,1]}));
        Assert.Throws<StudyException>(()=>Read(s with{DecisionStages=[0]}));
        Assert.Throws<StudyException>(()=>Read(s with{DecisionStages=[0,4]}));
        Assert.Throws<StudyException>(()=>Read(s with{Scenarios=s.Scenarios.Select(x=>x with{InformationPath=["unexpected"]}).ToArray()}));
        var zero=JointPolicySolver.Solve(Read(s with{Objective="cvar-cost",Confidence=0}),30);
        Assert.Equal(Q.Of(15),zero.Verdict!.Objective);
        Assert.Equal(zero.Verdict.ExpectedCost,zero.Verdict.ConditionalTailCost);
        var tail=JointPolicySolver.Solve(Read(s with{Objective="cvar-cost",Confidence=Q.Of(3,4)}),30);
        Assert.Equal(Q.Of(15),tail.Verdict!.Objective);
        Assert.Equal(tail.Verdict.WorstCost,tail.Verdict.ConditionalTailCost);
    }
}
