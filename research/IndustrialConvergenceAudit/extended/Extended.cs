using System.Numerics;
using ScaleBench;
using WowDi.Research.Sparse;
using WowDi.Research.Certificates;
int total=0,failed=0;
void Check(string name, Func<bool> test){total++;try{if(!test()){failed++;Console.WriteLine("FAIL "+name);}else Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("ERROR "+name+" "+e);}}
var rng=new Random(7281);
Check("rational arithmetic vs cross-multiplied independent oracle (20000 cases)",()=>{
    for(int i=0;i<20000;i++){
        long a=rng.NextInt64(-1000000,1000001),b=rng.NextInt64(1,1000001),c=rng.NextInt64(-1000000,1000001),d=rng.NextInt64(1,1000001);
        var x=Q.Of(a,b);var y=Q.Of(c,d);
        bool Eq(Q z,BigInteger n,BigInteger den)=>z.N*den==n*z.D&&z.D>0&&BigInteger.GreatestCommonDivisor(BigInteger.Abs(z.N),z.D)==1;
        if(!Eq(x+y,(BigInteger)a*d+(BigInteger)c*b,(BigInteger)b*d)||!Eq(x-y,(BigInteger)a*d-(BigInteger)c*b,(BigInteger)b*d)||!Eq(x*y,(BigInteger)a*c,(BigInteger)b*d))return false;
        if(c!=0&&!Eq(x/y,(BigInteger)a*d,(BigInteger)b*c))return false;
    }return true;
});
Check("bounds vs independent exhaustive integer oracle (2000 models)",()=>{
    for(int i=0;i<2000;i++){
        bool max=i%2==0;long ca=rng.Next(-5,6),cb=rng.Next(-5,6),aa=rng.Next(-4,5),ab=rng.Next(-4,5),rhs=rng.Next(-10,11),off=rng.Next(-5,6);
        var b=new SparseBuilder("finite",max);b.AddColumn(-2,3,true,ca);b.AddColumn(-2,3,true,cb);b.SetObjectiveOffset(off);
        b.AddRow([0,1],[aa,ab],null,rhs);var m=b.Build();
        long? opt=null;
        for(long x=-2;x<=3;x++)for(long y=-2;y<=3;y++)if(aa*x+ab*y<=rhs){long z=ca*x+cb*y+off;opt=opt is null?z:(max?Math.Max(z,opt.Value):Math.Min(z,opt.Value));}
        if(opt is null)continue;
        for(int j=0;j<4;j++){var y=Q.Of(rng.Next(-10,11),rng.Next(1,5));var cert=SafeBound.Compute(m,[y]);if(cert.Bound is not {} v||(max?v<opt.Value:v>opt.Value))return false;}
    }return true;
});
Check("valid mixed rational MPS (sense, offset, ranges, explicit bounds)",()=>{
    var f=Path.GetTempFileName();try{
        File.WriteAllText(f,"NAME TEST\nOBJSENSE\n MAX\nROWS\n N OBJ\n E R\nCOLUMNS\n X OBJ 1.25 R 2\n Y OBJ -0.5 R 1\nRHS\n RHS1 R 4 OBJ -3\nRANGES\n RNG1 R -2\nBOUNDS\n BV BND X\n LO BND Y -1.5\n UP BND Y 5e0\nENDATA\n");
        var m=Mps.Read(f,out var names);return names.SequenceEqual(new[]{"X","Y"})&&m.Maximize&&m.Integer[0]&&!m.Integer[1]&&m.Pool[m.ObjectiveOffset]==3&&m.Pool[m.Objective[0]]==Q.Of(5,4)&&m.Pool[m.Objective[1]]==Q.Of(-1,2)&&m.Pool[m.RowLower[0]]==2&&m.Pool[m.RowUpper[0]]==4&&m.Pool[m.ColLower[1]]==Q.Of(-3,2);
    }finally{File.Delete(f);}
});
Check("valid implied box accepted",()=>{
    var b=new SparseBuilder("implied",false);b.AddColumn(null,null,false,1);b.AddRow([0],[1L],3,5);var m=b.Build();
    return SafeBound.Compute(m,[Q.Zero],(new Q?[]{3},new Q?[]{5})).Bound==3;
});
Check("fractional objective not rounded",()=>{
    var b=new SparseBuilder("fractional",false);b.AddColumn(1,1,true,Q.Of(1,3));var m=b.Build();
    return SafeBound.Compute(m,Array.Empty<Q>()).Bound==Q.Of(1,3);
});
Console.WriteLine($"groups={total}; failures={failed}");return failed==0?0:1;
