using System.Numerics;
using ScaleBench;
using WowDi.Research.Sparse;
using WowDi.Research.Certificates;

int failures=0;
void Check(string name, Func<bool> test)
{
    try { bool ok=test(); Console.WriteLine($"{name}: {(ok?"PASS":"FAIL")}"); if(!ok) failures++; }
    catch(Exception e) { Console.WriteLine($"{name}: ERROR {e.GetType().Name}"); failures++; }
}
bool Refuses(Action a) { try { a(); return false; } catch(OverflowException){return true;} catch(FormatException){return true;} catch(NotSupportedException){return true;} catch(ArgumentException){return true;} }
var big=Q.Of(BigInteger.One<<4095,BigInteger.One);
Check("bounded integer addition",()=>Refuses(()=>{_ = big+big;}));
Check("bounded integer multiplication",()=>Refuses(()=>{_ = big*big;}));
Check("default rational equals canonical zero",()=>default(Q)==Q.Zero);
Check("exact scientific fraction",()=>Q.Parse("-1.25e-3")==Q.Of(-1,800));
var b=new SparseBuilder("box-counterexample",false);
b.AddColumn(0,10,false,1); var m=b.Build();
Check("original box bound",()=>SafeBound.Compute(m,Array.Empty<Q>()).Bound==Q.Zero);
Check("untrusted box cannot certify false bound",()=> {
    try {var c=SafeBound.Compute(m,Array.Empty<Q>(),(new Q?[]{5},new Q?[]{10})); return c.Bound is null||c.Bound<=Q.Zero;}
    catch(ArgumentException){return true;}
});
string head="NAME TEST\nROWS\n N OBJ\n L R\nCOLUMNS\n";
string tail="RHS\n RHS1 R 1\nENDATA\n";
bool RejectMps(string input)
{
    var f=Path.GetTempFileName();
    try{File.WriteAllText(f,input);return Refuses(()=>Mps.Read(f));}
    finally{File.Delete(f);}
}
Check("MPS unknown row",()=>RejectMps(head+" X OBJ 1 GHOST 2\n"+tail));
Check("MPS incomplete coefficient pair",()=>RejectMps(head+" X OBJ 1 R\n"+tail));
Check("MPS missing ENDATA",()=>RejectMps(head+" X OBJ 1 R 1\nRHS\n RHS1 R 1\n"));
Check("MPS unknown section",()=>RejectMps(head+" X OBJ 1 R 1\nUNKNOWN\n ignored content\n"+tail));
Check("MPS multiple RHS sets",()=>RejectMps(head+" X OBJ 1 R 1\nRHS\n RHS1 R 1\n RHS2 R 9\nENDATA\n"));
Check("MPS invalid objective sense",()=>RejectMps("NAME TEST\nOBJSENSE MAYBE\n"+head.Substring(10)+" X OBJ 1 R 1\n"+tail));
Console.WriteLine($"failures={failures}"); return failures==0?0:1;
