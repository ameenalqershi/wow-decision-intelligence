using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using WowDi.Research.Sparse;
namespace IndustrialGeneralMath;

// Explicit restricted free-format MPS profile. Unsupported syntax is refused, never ignored.
// No solver or producer parser is invoked. Bounds of integer-marker columns must be explicit.
internal sealed record SourceModel(LinearModel Model,string SourceSha256,string SemanticSha256);
internal static class StrictMps
{
    private const int MaxBytes=32*1024*1024, MaxLine=16384, MaxRows=250000, MaxCols=250000, MaxTerms=2000000;
    private sealed class Col(string name,bool marked)
    {
        public string Name=name;
        public bool Marked=marked,Integer=marked,HasLower,HasUpper;
        public Q? Lower=Q.Zero,Upper;
        public Q Cost;
    }
    private sealed class Row(string name,char kind)
    {
        public string Name=name;public char Kind=kind;
        public Q Rhs;public Q? Range;
        public Dictionary<int,Q> Terms=[];
    }
    internal static SourceModel Read(string path,bool explicitUpperProfile=false)
    {
        using var raw=File.OpenRead(path);
        if(raw.Length>MaxBytes)throw new NotSupportedException("compressed source limit");
        using var buffer=new MemoryStream();
        byte[] rawBlock=new byte[8192];int rawRead;
        while((rawRead=raw.Read(rawBlock))!=0){if(buffer.Length+rawRead>MaxBytes)throw new NotSupportedException("source limit");buffer.Write(rawBlock,0,rawRead);}
        byte[] original=buffer.ToArray();
        using var source=new MemoryStream(original,false);
        using var expanded=path.EndsWith(".gz",StringComparison.Ordinal)?new GZipStream(source,CompressionMode.Decompress):null;
        Stream input=expanded is null?source:expanded;
        using var bounded=new MemoryStream();
        byte[] block=new byte[8192];int n;
        while((n=input.Read(block))!=0){if(bounded.Length+n>MaxBytes)throw new NotSupportedException("decompressed source limit");bounded.Write(block,0,n);}
        var content=bounded.ToArray();
        if(expanded is not null)CheckGzipTrailer(original,content);
        if(content.Any(c=>c>127||c<32&&c is not (9 or 10 or 13)))throw new FormatException("non ASCII source");
        var model=Parse(Encoding.ASCII.GetString(content),explicitUpperProfile);
        return new(model,Convert.ToHexString(SHA256.HashData(original)),SemanticHash(model));
    }
    private static void CheckGzipTrailer(byte[] raw,byte[] data)
    {
        if(raw.Length<18||raw[0]!=0x1f||raw[1]!=0x8b||raw[2]!=8)throw new FormatException("gzip header");
        var size=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(raw.Length-4));
        var expected=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(raw.Length-8));
        uint crc=uint.MaxValue;
        foreach(byte b in data){crc^=b;for(int i=0;i<8;i++)crc=(crc&1)!=0?(crc>>1)^0xedb88320U:crc>>1;}
        if(size!=(uint)data.Length||~crc!=expected)throw new FormatException("gzip size or CRC");
    }
    internal static LinearModel Parse(string text,bool explicitUpperProfile=false)
    {
        if(text.Length>MaxBytes)throw new NotSupportedException("source limit");
        var rows=new List<Row>();var cols=new List<Col>();
        var rowMap=new Dictionary<string,int>(StringComparer.Ordinal);
        var colMap=new Dictionary<string,int>(StringComparer.Ordinal);
        var vectors=new Dictionary<string,string>(StringComparer.Ordinal);
        var rhsSeen=new HashSet<string>(StringComparer.Ordinal);
        var rangeSeen=new HashSet<string>(StringComparer.Ordinal);
        string? objective=null;Q offset=0;bool maximize=false,marked=false,sense=false,ended=false;
        int stage=0,terms=0;
        string section="";
        Q Number(string token)=>ExactToken.Parse(token,false);
        void Need(bool ok,string reason){if(!ok)throw new FormatException(reason);}
        void Vector(string sec,string name)
        {if(vectors.TryGetValue(sec,out var old)&&old!=name)throw new NotSupportedException("multiple vectors require selection");vectors[sec]=name;}
        void Sense(string token){Need(!sense&&token is "MIN" or "MAX" or "MINIMIZE" or "MAXIMIZE","objective sense");sense=true;maximize=token.StartsWith("MAX",StringComparison.Ordinal);}
        using var reader=new StringReader(text);
        string? line;
        while((line=reader.ReadLine())!=null)
        {
            if(line.Length>MaxLine)throw new NotSupportedException("line limit");
            if(line.Length==0||line[0]=='*')continue;
            var f=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);if(f.Length==0)continue;
            Need(!ended,"content after ENDATA");
            if(!char.IsWhiteSpace(line[0]))
            {
                section=f[0];
                int next=section switch{"NAME"=>1,"OBJSENSE"=>2,"ROWS"=>3,"COLUMNS"=>4,"RHS"=>5,"RANGES"=>6,"BOUNDS"=>7,"ENDATA"=>8,_=>throw new NotSupportedException("section "+section)};
                Need(next>stage,"section order or duplicate");
                if(next==1)
                {
                    // Restricted legacy NAME annotation (e.g. STOCFOR1 (STOCHFOR)).
                    // A single identifier in parentheses is metadata, never model semantics.
                    bool alias=f.Length==3&&f[2].Length>=3&&f[2][0]=='('&&f[2][^1]==')'&&
                        f[2][1..^1].All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or '.');
                    Need(stage==0&&(f.Length is 1 or 2||alias),"NAME");
                }
                else if(next==2){Need(stage==1&&f.Length is 1 or 2,"OBJSENSE");if(f.Length==2)Sense(f[1]);}
                else
                {
                    Need(f.Length==1,"section header");
                    if(next==3)Need(stage is 1 or 2 && (stage!=2||sense),"ROWS ordering");
                    if(next==4)Need(stage==3&&objective is not null,"COLUMNS ordering");
                    if(next>=5)Need(stage>=4&&!marked,"missing COLUMNS or unclosed marker");
                    if(next==8)ended=true;
                }
                stage=next;continue;
            }
            switch(section)
            {
                case "OBJSENSE":Need(f.Length==1,"sense fields");Sense(f[0]);break;
                case "ROWS":
                    Need(f.Length==2&&f[0].Length==1&&f[0][0] is 'N' or 'E' or 'L' or 'G',"row syntax");
                    Need(f[1]!=objective&&!rowMap.ContainsKey(f[1]),"duplicate row");
                    if(f[0]=="N"){if(objective!=null)throw new NotSupportedException("multiple free rows");objective=f[1];}
                    else {if(rows.Count>=MaxRows)throw new NotSupportedException("row limit");rowMap.Add(f[1],rows.Count);rows.Add(new(f[1],f[0][0]));}
                    break;
                case "COLUMNS":
                    if(f.Length==3&&f[1]=="'MARKER'")
                    {Need((!marked&&f[2]=="'INTORG'")||(marked&&f[2]=="'INTEND'"),"marker sequence");marked=!marked;break;}
                    Need(f.Length is 3 or 5,"column pairs");
                    if(!colMap.TryGetValue(f[0],out int ci)){if(cols.Count>=MaxCols)throw new NotSupportedException("column limit");ci=cols.Count;colMap.Add(f[0],ci);cols.Add(new(f[0],marked));}
                    var col=cols[ci];Need(col.Marked==marked,"column marker conflict");
                    for(int i=1;i<f.Length;i+=2)
                    {
                        if(++terms>MaxTerms)throw new NotSupportedException("term limit");
                        Q q=Number(f[i+1]);
                        if(f[i]==objective)col.Cost+=q;
                        else {Need(rowMap.ContainsKey(f[i]),"unknown column row");var dict=rows[rowMap[f[i]]].Terms;dict[ci]=dict.GetValueOrDefault(ci)+q;}
                    }
                    break;
                case "RHS":case "RANGES":
                    Need(f.Length is 3 or 5,"explicit vector pairs");Vector(section,f[0]);
                    for(int i=1;i<f.Length;i+=2)
                    {
                        var name=f[i];Q q=Number(f[i+1]);
                        if(section=="RHS"){Need(rhsSeen.Add(name),"duplicate RHS");if(name==objective)offset=Q.Zero-q;else{Need(rowMap.ContainsKey(name),"unknown RHS row");rows[rowMap[name]].Rhs=q;}}
                        else {Need(rangeSeen.Add(name)&&rowMap.ContainsKey(name),"invalid RANGES row");rows[rowMap[name]].Range=q;}
                    }
                    break;
                case "BOUNDS":
                    Need(f.Length is 3 or 4,"bound fields");Vector(section,f[1]);Need(colMap.ContainsKey(f[2]),"unknown bound column");
                    var v=cols[colMap[f[2]]];string kind=f[0];
                    bool valued=kind is "LO" or "UP" or "FX" or "LI" or "UI";
                    bool plain=kind is "FR" or "MI" or "PL" or "BV";
                    if(!valued&&!plain)throw new NotSupportedException("bound "+kind);
                    Need(f.Length==(valued?4:3),"bound arity");Q? val=valued?Number(f[3]):null;
                    bool lower=kind is "LO" or "LI" or "FX" or "FR" or "MI" or "BV";
                    bool upper=kind is "UP" or "UI" or "FX" or "FR" or "PL" or "BV";
                    Need(!(lower&&v.HasLower)&&!(upper&&v.HasUpper),"overlapping bounds");
                    if(kind is "BV" or "LI" or "UI")v.Integer=true;
                    if(lower){v.HasLower=true;v.Lower=kind switch{"BV"=>Q.Zero,"MI" or "FR"=>null,_=>val};}
                    if(upper){v.HasUpper=true;v.Upper=kind switch{"BV"=>Q.One,"PL" or "FR"=>null,_=>val};}
                    break;
                default:throw new FormatException("unexpected data");
            }
        }
        Need(ended&&objective!=null&&cols.Count>0,"incomplete source");
        foreach(var v in cols)
        {
            if(v.Marked&&!(v.HasLower&&v.HasUpper)&&!(explicitUpperProfile&&!v.HasLower&&v.HasUpper&&v.Upper is {} explicitUpper&&explicitUpper.Sign>=0))throw new NotSupportedException("integer marker requires explicit lower and upper bounds");
            if(!v.HasLower&&v.Upper is {} u&&u.Sign<0)throw new NotSupportedException("negative upper with implicit lower");
            Need(v.Lower is null||v.Upper is null||v.Lower<=v.Upper,"contradictory column bounds");
        }
        var resultRows=rows.Select(r=>{
            Q? lo=r.Kind=='L'?null:r.Rhs, hi=r.Kind=='G'?null:r.Rhs;
            if(r.Range is {} q)
            {
                if(r.Kind=='L')lo=r.Rhs-Q.Abs(q);
                else if(r.Kind=='G')hi=r.Rhs+Q.Abs(q);
                else if(q.Sign<0)lo=r.Rhs+q;else hi=r.Rhs+q;
            }
            return new LinearRow(r.Name,lo,hi,r.Terms.Where(x=>x.Value.Sign!=0).OrderBy(x=>x.Key).Select(x=>(x.Key,x.Value)).ToArray());
        }).ToArray();
        return new(maximize,offset,cols.Select(v=>new Variable(v.Name,v.Lower,v.Upper,v.Integer,v.Cost)).ToArray(),resultRows);
    }
    // Length-prefixed canonical encoding, including names, domains, objective sense and offset.
    internal static string SemanticHash(LinearModel m)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string value){var b=Encoding.UTF8.GetBytes(value);Span<byte> length=stackalloc byte[4];System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(length,b.Length);hash.AppendData(length);hash.AppendData(b);}
        void Bound(Q? q)=>Add(q?.ToString()??"*");
        Add("UADIE-Linear-v1");Add(m.Maximize?"MAX":"MIN");Add(m.Offset.ToString());Add(m.Variables.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach(var v in m.Variables){Add(v.Name);Bound(v.Lower);Bound(v.Upper);Add(v.Integer?"I":"C");Add(v.Cost.ToString());}
        Add(m.Rows.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach(var r in m.Rows){Add(r.Name);Bound(r.Lower);Bound(r.Upper);Add(r.Terms.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));foreach(var (j,a) in r.Terms){Add(j.ToString(System.Globalization.CultureInfo.InvariantCulture));Add(a.ToString());}}
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
