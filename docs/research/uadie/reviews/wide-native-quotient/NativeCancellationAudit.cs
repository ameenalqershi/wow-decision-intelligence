using System.Diagnostics;
using System.Text.Json;
using Google.OrTools.Sat;
internal static class NativeCancellationAudit
{
    private sealed class Signal(ManualResetEventSlim ready):CpSolverSolutionCallback{
        public override void OnSolutionCallback()=>ready.Set();
    }
    internal static void Run(){
        int passed=0;
        for(int seed=3570101;seed<3570104;seed++){
            var rng=new Random(seed);int n=280;
            var m=new CpModel();var x=Enumerable.Range(0,n).Select(i=>m.NewBoolVar("v"+i)).ToArray();
            var edges=new List<(int,int)>();
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)if(rng.NextDouble()<.20){edges.Add((i,j));m.Add(x[i]+x[j]<=1);}
            m.Maximize(LinearExpr.Sum(x));foreach(var v in x)m.AddHint(v,0);
            foreach(bool cancel in new[]{false,true}){
                using var solver=new CpSolver{StringParameters="num_search_workers:1 random_seed:7 cp_model_presolve:false symmetry_level:0 max_time_in_seconds:2"};
                using var ready=new ManualResetEventSlim();using var done=new ManualResetEventSlim();using var callback=new Signal(ready);
                long request=0,returned=0;bool active=false;
                var clock=Stopwatch.StartNew();
                var worker=new Thread(()=>{
                    if(!cancel)return;
                    if(!ready.Wait(3000))return;
                    if(done.IsSet)return;
                    active=true;request=clock.ElapsedTicks;
                    solver.StopSearch();
                    returned=clock.ElapsedTicks;
                }){IsBackground=true};
                worker.Start();
                var status=solver.Solve(m,callback);long finish=clock.ElapsedTicks;done.Set();worker.Join();
                long? value=null;
                if(status is CpSolverStatus.Feasible or CpSolverStatus.Optimal){
                    var bits=x.Select(v=>solver.Value(v)).ToArray();
                    if(bits.Any(b=>b is not (0 or 1))||edges.Any(e=>bits[e.Item1]+bits[e.Item2]>1))throw new Exception("witness");
                    value=bits.Sum();if(value!=solver.ObjectiveValue)throw new Exception("objective");
                }
                bool valid=!cancel||active&&request>0&&request<finish&&returned>0&&status==CpSolverStatus.Feasible&&finish<Stopwatch.Frequency*1.8;
                if(cancel&&valid)passed++;
                Console.WriteLine(JsonSerializer.Serialize(new{seed,cancel,status=status.ToString(),value,active,requestMs=request*1000d/Stopwatch.Frequency,stopReturnMs=returned*1000d/Stopwatch.Frequency,finishMs=finish*1000d/Stopwatch.Frequency,valid}));
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new{kind="summary",attempts=3,passed,valid=passed==3}));
        if(passed!=3)throw new Exception("active cancellation gate");
    }
}
