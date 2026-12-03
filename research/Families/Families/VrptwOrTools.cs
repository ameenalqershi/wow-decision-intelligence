using Google.OrTools.ConstraintSolver;
using Google.Protobuf.WellKnownTypes;

namespace WowDi.Research.Families;

/// <summary>Equal-problem baseline: OR-Tools Routing (CP + local search, Guided Local Search metaheuristic) on the
/// SAME integer data (x10 distances = travel times, capacity, time windows, vehicle limit). Its routes are re-checked
/// by VrptwVerifier; OR-Tools gives no optimality bound.</summary>
public static class VrptwOrTools
{
    public sealed record Result(string Status,List<List<int>>? Routes,long? Distance,double Seconds);

    public static Result Solve(Vrptw p,double seconds)
    {
        var sw=System.Diagnostics.Stopwatch.StartNew();
        var D=p.D;int n=p.Nodes;
        var mgr=new RoutingIndexManager(n,p.Vehicles,0);var routing=new RoutingModel(mgr);
        int dist=routing.RegisterTransitCallback((long i,long j)=>D[mgr.IndexToNode(i),mgr.IndexToNode(j)]);
        routing.SetArcCostEvaluatorOfAllVehicles(dist);
        int time=routing.RegisterTransitCallback((long i,long j)=>{int a=mgr.IndexToNode(i),b=mgr.IndexToNode(j);return (a==0?0:p.Service[a])+D[a,b];});
        routing.AddDimension(time,p.Due[0],p.Due[0],false,"Time");
        var td=routing.GetMutableDimension("Time");
        for(int c=1;c<n;c++)td.CumulVar(mgr.NodeToIndex(c)).SetRange(p.Ready[c],p.Due[c]);
        for(int v=0;v<p.Vehicles;v++){td.CumulVar(routing.Start(v)).SetRange(p.Ready[0],p.Due[0]);td.CumulVar(routing.End(v)).SetRange(p.Ready[0],p.Due[0]);}
        int dem=routing.RegisterUnaryTransitCallback((long i)=>p.Demand[mgr.IndexToNode(i)]);
        routing.AddDimensionWithVehicleCapacity(dem,0,Enumerable.Repeat((long)p.Capacity,p.Vehicles).ToArray(),true,"Load");
        var prm=operations_research_constraint_solver.DefaultRoutingSearchParameters();
        prm.FirstSolutionStrategy=FirstSolutionStrategy.Types.Value.ParallelCheapestInsertion;
        prm.LocalSearchMetaheuristic=LocalSearchMetaheuristic.Types.Value.GuidedLocalSearch;
        prm.TimeLimit=new Duration{Seconds=(long)seconds,Nanos=(int)((seconds-(long)seconds)*1e9)};
        var sol=routing.SolveWithParameters(prm);
        if(sol is null)return new(routing.GetStatus().ToString(),null,null,sw.Elapsed.TotalSeconds);
        var routes=new List<List<int>>();
        for(int v=0;v<p.Vehicles;v++)
        {
            var r=new List<int>();long idx=routing.Start(v);
            while(!routing.IsEnd(idx)){idx=sol.Value(routing.NextVar(idx));if(!routing.IsEnd(idx))r.Add(mgr.IndexToNode(idx));}
            if(r.Count>0)routes.Add(r);
        }
        return new(routing.GetStatus().ToString(),routes,sol.ObjectiveValue(),sw.Elapsed.TotalSeconds);
    }
}
