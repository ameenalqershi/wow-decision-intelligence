using System.IO.Compression;
using WowDi.Research.Sparse;

namespace ScaleBench;

/// <summary>Free-format MPS reader (MIPLIB/Netlib). Decimal literals are parsed to exact rationals (no binary rounding).
/// Supports ROWS N/E/L/G, COLUMNS with INTORG/INTEND markers, RHS (including objective constant), RANGES, BOUNDS
/// UP/LO/FX/FR/MI/PL/BV/LI/UI and OBJSENSE MAX. Semi-continuous and SOS sections are rejected explicitly.</summary>
public static class Mps
{
    public static SparseModel Read(string path)=>Read(path,out _);

    /// <summary>As <see cref="Read(string)"/>, also returning column names in model order (for certificate cross-checks).</summary>
    public static SparseModel Read(string path,out string[] columnNames)
    {
        using Stream raw=File.OpenRead(path);
        using Stream s=path.EndsWith(".gz",StringComparison.Ordinal)?new GZipStream(raw,CompressionMode.Decompress):raw;
        using var reader=new StreamReader(s);
        string section="";string? objRow=null;bool maximize=false,inInt=false;
        var rowType=new Dictionary<string,char>(StringComparer.Ordinal);var rowOrder=new List<string>();
        var colIndex=new Dictionary<string,int>(StringComparer.Ordinal);var colInt=new List<bool>();
        var entries=new List<(int Row,int Col,Q V)>();var cost=new Dictionary<int,Q>();
        var rhs=new Dictionary<string,Q>(StringComparer.Ordinal);var range=new Dictionary<string,Q>(StringComparer.Ordinal);
        var lo=new Dictionary<int,Q?>();var hi=new Dictionary<int,Q?>();Q offset=Q.Zero;
        var rowId=new Dictionary<string,int>(StringComparer.Ordinal);
        string? line;
        var sections=new HashSet<string>(StringComparer.Ordinal);
        var seenRows=new HashSet<string>(StringComparer.Ordinal);
        var rhsNames=new HashSet<string>(StringComparer.Ordinal);
        var rangeNames=new HashSet<string>(StringComparer.Ordinal);
        var boundNames=new HashSet<string>(StringComparer.Ordinal);
        var rhsRows=new HashSet<string>(StringComparer.Ordinal);
        var rangeRows=new HashSet<string>(StringComparer.Ordinal);
        bool ended=false, senseSeen=false;
        void Sense(string value)
        {
            if(senseSeen || value is not ("MAX" or "MAXIMIZE" or "MIN" or "MINIMIZE"))
                throw new FormatException("Invalid or repeated objective sense.");
            senseSeen=true;maximize=value is "MAX" or "MAXIMIZE";
        }
        void PairRows(string[] fields, HashSet<string> names, HashSet<string> rows)
        {
            if(fields.Length is not (3 or 5))throw new NotSupportedException("Explicit single named vector required.");
            names.Add(fields[0]);if(names.Count!=1)throw new NotSupportedException("Multiple vectors require explicit selection.");
            for(int k=1;k<fields.Length;k+=2)
                if(!seenRows.Contains(fields[k])||!rows.Add(fields[k]))throw new FormatException("Unknown or duplicate vector row.");
        }
        while((line=reader.ReadLine())!=null)
        {
            if(line.Length==0||line[0]=='*')continue;
            var f=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(f.Length==0)continue;
            if(ended)throw new FormatException("Content after ENDATA.");
            if(!char.IsWhiteSpace(line[0]))
            {
                section=f[0];
                if(section is not ("NAME" or "OBJSENSE" or "ROWS" or "COLUMNS" or "RHS" or "RANGES" or "BOUNDS" or "ENDATA"))
                    throw new NotSupportedException("MPS section "+section);
                if(!sections.Add(section))throw new FormatException("Repeated section.");
                if(section=="OBJSENSE"&&f.Length==2)Sense(f[1]);
                else if(section!="NAME"&&f.Length!=1)throw new FormatException("Invalid section header.");
                if(section=="ENDATA"){ended=true;if(inInt)throw new FormatException("Unclosed integer marker.");}
                continue;
            }
            switch(section)
            {
                case "OBJSENSE":if(f.Length!=1)throw new FormatException("Invalid sense");Sense(f[0]);break;
                case "ROWS":
                    if(f.Length!=2||f[0].Length!=1||!seenRows.Add(f[1]))throw new FormatException("Malformed or duplicate row.");
                    var t=char.ToUpperInvariant(f[0][0]);
                    if(t=='N'){objRow??=f[1];if(f[1]!=objRow)throw new NotSupportedException("Multiple free rows.");}
                    else{rowType[f[1]]=t;rowId[f[1]]=rowOrder.Count;rowOrder.Add(f[1]);}
                    break;
                case "COLUMNS":
                    if(f.Length==3&&f[1]=="'MARKER'"){if(f[2]=="'INTORG'"&&!inInt)inInt=true;else if(f[2]=="'INTEND'"&&inInt)inInt=false;else throw new FormatException("Invalid integer marker");break;}
                    if(f.Length is not (3 or 5))throw new FormatException("Incomplete column pair.");
                    if(!colIndex.TryGetValue(f[0],out var c)){c=colIndex.Count;colIndex.Add(f[0],c);colInt.Add(inInt);}
                    for(int k=1;k+1<f.Length;k+=2)
                    {
                        var v=Q.Parse(f[k+1]);
                        if(f[k]==objRow)cost[c]=cost.GetValueOrDefault(c,Q.Zero)+v;
                        else if(rowId.TryGetValue(f[k],out var ri))entries.Add((ri,c,v));
                        else throw new FormatException("Unknown column row.");
                    }
                    break;
                case "RHS":
                    PairRows(f,rhsNames,rhsRows);
                    for(int k=f.Length%2==0?0:1;k+1<f.Length;k+=2)
                    {if(f[k]==objRow)offset=-Q.Parse(f[k+1]);else rhs[f[k]]=Q.Parse(f[k+1]);}
                    break;
                case "RANGES":
                    PairRows(f,rangeNames,rangeRows);
                    if(rangeRows.Contains(objRow!))throw new FormatException("Objective range.");
                    for(int k=f.Length%2==0?0:1;k+1<f.Length;k+=2)range[f[k]]=Q.Parse(f[k+1]);
                    break;
                case "BOUNDS":
                    if(f.Length is not (3 or 4))throw new FormatException("Invalid bound.");
                    boundNames.Add(f[1]);if(boundNames.Count!=1)throw new NotSupportedException("Multiple bound vectors.");
                    var type=f[0];if(!colIndex.TryGetValue(f[2],out var col))throw new FormatException("Unknown bound column.");Q? val=f.Length>3?Q.Parse(f[3]):null;
                    switch(type)
                    {
                        case "UP":hi[col]=val;if(val!.Value.Sign<0&&!lo.ContainsKey(col))lo[col]=null;break;
                        case "LO":lo[col]=val;break;
                        case "FX":lo[col]=val;hi[col]=val;break;
                        case "FR":lo[col]=null;hi[col]=null;break;
                        case "MI":lo[col]=null;break;
                        case "PL":hi[col]=null;break;
                        case "BV":lo[col]=Q.Zero;hi[col]=Q.One;colInt[col]=true;break;
                        case "LI":lo[col]=val;colInt[col]=true;break;
                        case "UI":hi[col]=val;colInt[col]=true;break;
                        default:throw new NotSupportedException("MPS bound "+type);
                    }
                    break;
                default:throw new FormatException("Unexpected section data.");
            }
        }
        if(!ended||objRow is null||!sections.Contains("ROWS")||!sections.Contains("COLUMNS")||sections.Contains("OBJSENSE")&&!senseSeen)throw new FormatException("Incomplete MPS.");
        columnNames=new string[colIndex.Count];foreach(var (name,idx) in colIndex)columnNames[idx]=name;
        var b=new SparseBuilder(Path.GetFileName(path),maximize);
        for(int c=0;c<colIndex.Count;c++)
            b.AddColumn(lo.TryGetValue(c,out var l)?l:Q.Zero,hi.TryGetValue(c,out var h)?h:null,colInt[c],cost.GetValueOrDefault(c,Q.Zero));
        if(offset.Sign!=0)b.SetObjectiveOffset(offset);
        var byRow=entries.GroupBy(e=>e.Row).ToDictionary(g=>g.Key,g=>g.ToArray());
        for(int i=0;i<rowOrder.Count;i++)
        {
            var name=rowOrder[i];var r=rhs.GetValueOrDefault(name,Q.Zero);Q? rl,ru;
            switch(rowType[name])
            {
                case 'E':rl=r;ru=r;if(range.TryGetValue(name,out var re)){if(re.Sign>0)ru=r+re;else rl=r+re;}break;
                case 'L':rl=null;ru=r;if(range.TryGetValue(name,out var rL))rl=r-Q.Abs(rL);break;
                case 'G':rl=r;ru=null;if(range.TryGetValue(name,out var rG))ru=r+Q.Abs(rG);break;
                default:throw new NotSupportedException("row type");
            }
            var es=byRow.GetValueOrDefault(i)??[];
            b.AddRow(es.Select(e=>e.Col).ToArray(),es.Select(e=>e.V).ToArray(),rl,ru);
        }
        return b.Build();
    }
}
