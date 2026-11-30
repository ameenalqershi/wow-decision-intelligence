using System.Numerics;
using WowDi.Research.Sparse;
namespace IndustrialGeneralMath;
internal static class LinearTests
{
    internal static void Run()
    {
        int checks=0;
        void Need(bool ok,string name){if(!ok)throw new Exception(name);checks++;}
        Q F(long n,long d)=>Q.Of(n,d);
        var min=new LinearModel(false,F(1,3),[new("x",0,null,false,2),new("y",0,null,false,3)],
            [new("demand",F(5,2),null,[(0,1),(1,1)])]);
        var x=new Q[]{F(5,2),0};
        var r=ExactLinear.Check(min,x,[2]);
        Need(r.Status==Verdict.ProvenOptimal&&r.Objective==F(16,3)&&r.Bound==r.Objective,"LP min");
        Need(ExactLinear.Check(min,[2,0],[2]).Status==Verdict.Rejected,"wrong primal");
        Need(ExactLinear.Check(min,x,[-2]).Status==Verdict.VerifiedFeasible,"invalid dual side");
        Need(ExactLinear.Check(min,x,[1]).Status==Verdict.CertifiedGap,"weaker bound");
        var max=new LinearModel(true,F(-1,2),[new("x",0,null,false,1),new("y",0,null,false,2)],
            [new("cap",null,F(7,2),[(0,1),(1,1)])]);
        r=ExactLinear.Check(max,[0,F(7,2)],[-2]);
        Need(r.Status==Verdict.ProvenOptimal&&r.Objective==F(13,2),"LP max");
        var mixed=new LinearModel(false,F(1,7),[new("i",0,3,true,1),new("c",0,null,false,F(1,2))],
            [new("d",F(3,2),null,[(0,1),(1,1)])]);
        r=ExactLinear.Check(mixed,[0,F(3,2)],[F(1,2)]);
        Need(r.Status==Verdict.ProvenOptimal&&r.Objective==F(25,28),"mixed exact");
        Need(ExactLinear.Check(mixed,[F(1,2),1],[F(1,2)]).Status==Verdict.Rejected,"integer fraction");
        var infeasible=new LinearModel(false,0,[new("x",0,1,false,0)],[new("r",2,null,[(0,1)])]);
        Need(ExactLinear.Infeasible(infeasible,[1]).Status==Verdict.ProvenInfeasible,"Farkas");
        Need(ExactLinear.Infeasible(infeasible,[0]).Status==Verdict.Rejected,"wrong Farkas");
        var unbounded=new LinearModel(false,0,[new("x",0,null,false,-1),new("y",null,null,false,0)],[new("r",0,0,[(0,1),(1,-1)])]);
        Need(ExactLinear.Unbounded(unbounded,[0,0],[1,1]).Status==Verdict.ProvenUnbounded,"ray");
        Need(ExactLinear.Unbounded(unbounded,[0,0],[1,0]).Status==Verdict.Rejected,"row ray invalid");
        Need(ExactLinear.Unbounded(unbounded,[0,0],[0,0]).Status==Verdict.Rejected,"zero ray");
        var rng=new Random(91827);
        int feasible=0;
        // Independent exhaustive enumeration on finite integer models.
        for(int k=0;k<5000;k++)
        {
            bool maximize=k%2==0;
            int a=rng.Next(-6,7),b=rng.Next(-6,7),c=rng.Next(-6,7),d=rng.Next(-6,7),cap=rng.Next(-10,11);
            var model=new LinearModel(maximize,F(-1,3),[new("x",-2,3,true,F(c,2)),new("y",-2,3,true,F(d,3))],
                [new("r",null,cap,new (int,int)[]{(0,a),(1,b)}.Where(p=>p.Item2!=0).Select(p=>(p.Item1,(Q)p.Item2)).ToArray())]);
            int? best=null;int bx=0,by=0;
            for(int i=-2;i<=3;i++)for(int j=-2;j<=3;j++)if(a*i+b*j<=cap)
            {int score=3*c*i+2*d*j-2;if(best is null||(maximize?score>best:score<best)){best=score;bx=i;by=j;}}
            if(best is null)continue;feasible++;
            for(int t=0;t<4;t++)
            {
                var check=ExactLinear.Check(model,[bx,by],[F(-rng.Next(0,12),rng.Next(1,8))]);
                Need(check.Status is Verdict.ProvenOptimal or Verdict.CertifiedGap && check.Objective==F(best.Value,6) &&
                    (maximize?check.Bound>=check.Objective:check.Bound<=check.Objective),"enumerated bound");
            }
        }
        Console.WriteLine($"linear_checks={checks}; feasible_enumerated_models={feasible}; PASS");
    }
}
