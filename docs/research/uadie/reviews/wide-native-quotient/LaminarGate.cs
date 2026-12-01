internal static class LaminarGate
{
    // Cheap necessary hint for unequal overlapping scopes. Not a proof or universal classifier.
    internal static bool Candidate(IntegralMatrix m){
        if(m.N<16||m.Rows.Length<2||m.Rows.Length>1022||!m.Rows.Any(r=>r.U>1&&r.Index.Length>2))return false;
        var size=new int[m.N];
        foreach(var r in m.Rows){
            int n=r.Index.Length;
            foreach(int i in r.Index){if(size[i]!=0&&size[i]!=n)return true;size[i]=n;}
        }
        return false;
    }
}
