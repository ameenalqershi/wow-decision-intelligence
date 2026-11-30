using AdvancedResearch.Dominance;
using AdvancedResearch.Span;
using IndustrialGeneralMath;
using WowDi.Research.Sparse;
namespace AdvancedResearch.Blocks;
internal sealed record BlockWire(string Schema,string ModelSha256,BlockPlan Plan,string[] Multipliers);
internal static class BlockWireModel
{
    // Separate profile: master rows can exceed the dominance verifier's per-row limit.
    // Retain global nnz and canonical wire/identity checks without changing previous paths.
    internal static Q Number(string s)
    {
        if(string.IsNullOrEmpty(s)||s.Length>2500)throw new FormatException("number");
        var q=Q.Parse(s);if(q.ToString()!=s)throw new FormatException("canonical number");return q;
    }
    private static Q? Optional(string? s)=>s is null?null:Number(s);
    private static string Id(string s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=256?s:throw new FormatException("identity");
    internal static LinearModel Read(WireModel w,CancellationToken ct)
    {
        if(w.Schema!="aai-model/1"||w.Variables.Length>SpanProof.MaxColumns||w.Rows.Length>SpanProof.MaxRows)throw new FormatException("dimensions");
        _=Id(w.Tenant);_=Id(w.Source);_=Id(w.Revision);
        var vars=new Variable[w.Variables.Length];var rows=new LinearRow[w.Rows.Length];long nnz=0;
        for(int j=0;j<vars.Length;j++){ct.ThrowIfCancellationRequested();var v=w.Variables[j];vars[j]=new(Id(v.Id),Optional(v.Lower),Optional(v.Upper),v.Integer,Number(v.Cost));}
        for(int i=0;i<rows.Length;i++)
        {
            ct.ThrowIfCancellationRequested();var r=w.Rows[i];nnz+=r.Terms.Length;if(nnz>SpanProof.MaxNnz)throw new FormatException("nnz");
            var terms=new (int,Q)[r.Terms.Length];
            for(int k=0;k<terms.Length;k++){ct.ThrowIfCancellationRequested();var t=r.Terms[k];terms[k]=(t.Column,Number(t.Coefficient));}
            rows[i]=new(Id(r.Id),Optional(r.Lower),Optional(r.Upper),terms);
        }
        var m=new LinearModel(w.Maximize,Number(w.Offset),vars,rows);
        return SpanProof.Admitted(m,ct)?m:throw new FormatException("model admission");
    }
}
