using System.IO.Compression;
using WowDi.Research.Sparse;
namespace IndustrialGeneralMath;
internal static class MpsTests
{
    internal static void Run()
    {
        int checks=0;
        void Need(bool ok,string name){if(!ok)throw new Exception(name);checks++;}
        string head="NAME TEST\nOBJSENSE MAX\nROWS\n N OBJ\n E EQ\n L L1\n G G1\nCOLUMNS\n X OBJ 1.25 EQ 1\n X EQ 1 L1 1\n Y OBJ -0.5 G1 1\n";
        string tail="RHS\n RHS1 EQ 4 L1 3\n RHS1 G1 1 OBJ -3\nRANGES\n RNG EQ -2 L1 2\n RNG G1 4\nBOUNDS\n BV B X\n LO B Y -1.5\n UP B Y 5\nENDATA\n";
        var m=StrictMps.Parse(head+tail);
        Need(StrictMps.SemanticHash(m)==StrictMps.SemanticHash(StrictMps.Parse((head+tail).Replace("NAME TEST","NAME TEST (ALT-1)"))),"NAME alias is nonsemantic");
        foreach(var header in new[]{"NAME TEST ALT","NAME TEST ()","NAME TEST (A B)","NAME TEST (ALT) EXTRA","NAME TEST ((ALT))","NAME TEST (A*B)"})
        {
            bool rejected=false;
            try{_=StrictMps.Parse((head+tail).Replace("NAME TEST",header));}catch(FormatException){rejected=true;}
            Need(rejected,"invalid NAME annotation accepted");
        }
        Need(m.Maximize&&m.Offset==3&&m.Variables.Length==2&&m.Rows.Length==3,"shape/sense/offset");
        Need(m.Variables[0].Integer&&m.Variables[0].Upper==1&&m.Variables[0].Cost==Q.Of(5,4),"binary");
        Need(!m.Variables[1].Integer&&m.Variables[1].Lower==Q.Of(-3,2)&&m.Variables[1].Upper==5,"continuous");
        Need(m.Rows[0].Lower==2&&m.Rows[0].Upper==4&&m.Rows[0].Terms.Single().Value==2,"negative equality range and duplicate sum");
        Need(m.Rows[1].Lower==1&&m.Rows[1].Upper==3&&m.Rows[2].Lower==1&&m.Rows[2].Upper==5,"L/G ranges");
        var r=ExactLinear.Check(m,[1,1],[0,0,0]);Need(r.Status==Verdict.CertifiedGap&&r.Objective==Q.Of(15,4),"source solution");
        string[] invalid=[
            (head+tail).Replace("ENDATA\n",""),
            (head+tail).Replace(" X EQ 1 L1 1"," X EQ 1 UNKNOWN 1"),
            (head+tail).Replace(" X EQ 1 L1 1"," X EQ 1 L1"),
            (head+tail).Replace("OBJSENSE MAX","OBJSENSE MAXIMUM"),
            (head+tail).Replace("RHS1 G1","RHS2 G1"),
            (head+tail).Replace("RHS1 G1 1","RHS1 EQ 1"),
            (head+tail).Replace(" RNG G1 4"," RNG OBJ 4"),
            (head+tail).Replace(" UP B Y 5"," UP B Y"),
            (head+tail).Replace(" BV B X"," BV B X 9"),
            (head+tail).Replace(" UP B Y 5"," UP B2 Y 5"),
            (head+tail).Replace(" UP B Y 5"," LO B Y 0"),
            (head+tail).Replace("ENDATA","SOS\nENDATA"),
            (head+tail)+"BOUNDS\n",
            (head+tail).Replace("COLUMNS\n","RHS\nCOLUMNS\n"),
            (head+tail).Replace(" X OBJ"," M 'MARKER' 'INTORG'\n X OBJ"),
            (head+tail).Replace(" Y OBJ"," M 'MARKER' 'INTEND'\n Y OBJ"),
            (head+tail).Replace(" X OBJ"," M 'MARKER' 'INTORG'\n X OBJ").Replace(" Y OBJ"," M2 'MARKER' 'INTEND'\n X OBJ 0\n Y OBJ")
        ];
        foreach(var t in invalid)
        {
            bool reject=false;try{_=StrictMps.Parse(t);}catch(FormatException){reject=true;}catch(NotSupportedException){reject=true;}
            Need(reject,"malformed source accepted");
        }
        string marked="NAME M\nROWS\n N O\nCOLUMNS\n A 'MARKER' 'INTORG'\n X O 1\n B 'MARKER' 'INTEND'\nBOUNDS\n LO B X 0\n PL B X\nENDATA\n";
        var mm=StrictMps.Parse(marked);Need(mm.Variables[0].Integer&&mm.Variables[0].Upper is null,"explicit marker domain");
        bool refusal=false;try{_=StrictMps.Parse(marked.Replace(" PL B X\n",""));}catch(NotSupportedException){refusal=true;}Need(refusal,"ambiguous marker default");
        string simple="NAME L\nROWS\n N O\n G D\nCOLUMNS\n X O 2 D 1\n Y O 3 D 1\nRHS\n RHS D 2.5\nENDATA\n";
        var lp=StrictMps.Parse(simple);Need(ExactLinear.Check(lp,[Q.Of(5,2),0],[2]).Status==Verdict.ProvenOptimal,"source exact LP");
        Need(StrictMps.SemanticHash(lp)!=StrictMps.SemanticHash(StrictMps.Parse(simple.Replace("2.5","2.6"))),"row identity");
        Need(StrictMps.SemanticHash(lp)!=StrictMps.SemanticHash(StrictMps.Parse(simple.Replace(" X O"," Z O"))),"variable identity");
        Need(StrictMps.SemanticHash(lp)==StrictMps.SemanticHash(StrictMps.Parse(simple.Replace("2.5","25e-1"))),"canonical exact decimal");
        var p=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".mps");var g=p+".gz";
        try
        {
            File.WriteAllText(p,simple);
            var plain=StrictMps.Read(p);
            File.WriteAllText(p,simple.Replace("NAME L","NAME L (ALIAS)"));
            var annotated=StrictMps.Read(p);
            Need(plain.SemanticSha256==annotated.SemanticSha256&&plain.SourceSha256!=annotated.SourceSha256,"alias byte identity retained");
            File.WriteAllText(p,simple);
            using(var f=File.Create(g))using(var z=new GZipStream(f,CompressionLevel.Optimal))using(var w=new StreamWriter(z))w.Write(simple);
            var a=StrictMps.Read(p);var b=StrictMps.Read(g);
            Need(a.SemanticSha256==b.SemanticSha256&&a.SourceSha256!=b.SourceSha256,"compressed source binding");
        }
        finally{File.Delete(p);File.Delete(g);}
        Console.WriteLine($"mps_checks={checks}; malformed_rejected={invalid.Length+1}; PASS");
    }
}
