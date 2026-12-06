using System.Globalization;
using System.Numerics;
using WowDi.Research.Sparse;

namespace WowDi.Research.Engine.General;

/// <summary>Physical/monetary units as products of atoms with integer exponents ("SAR/hour" = SAR^1 hour^-1). No
/// conversion is ever applied: "hour" and "minute" are different atoms; currencies are atoms too.</summary>
public sealed class Unit:IEquatable<Unit>
{
    public readonly SortedDictionary<string,int> Exp;
    public static readonly Unit One=new(new());
    Unit(SortedDictionary<string,int> e){Exp=e;}
    public static Unit Parse(string? text)
    {
        var e=new SortedDictionary<string,int>(StringComparer.Ordinal);
        if(string.IsNullOrWhiteSpace(text)||text=="1")return new(e);
        var parts=text.Replace(" ","").Split('/');
        if(parts.Length>2)throw new FormatException($"unit '{text}': at most one '/'");
        for(int i=0;i<parts.Length;i++)foreach(var a in parts[i].Split('*'))
        {
            if(a.Length==0||a=="1")continue;
            if(!a.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'))throw new FormatException($"unit '{text}': invalid atom '{a}'");
            e[a]=e.GetValueOrDefault(a)+(i==0?1:-1);if(e[a]==0)e.Remove(a);
        }
        return new(e);
    }
    public Unit Times(Unit o){var e=new SortedDictionary<string,int>(Exp,StringComparer.Ordinal);foreach(var (k,v) in o.Exp){e[k]=e.GetValueOrDefault(k)+v;if(e[k]==0)e.Remove(k);}return new(e);}
    public Unit Inverse(){var e=new SortedDictionary<string,int>(StringComparer.Ordinal);foreach(var (k,v) in Exp)e[k]=-v;return new(e);}
    public bool Equals(Unit? o)=>o is not null&&Exp.Count==o.Exp.Count&&Exp.All(kv=>o.Exp.TryGetValue(kv.Key,out var v)&&v==kv.Value);
    public override bool Equals(object? o)=>o is Unit u&&Equals(u);
    public override int GetHashCode()=>ToString().GetHashCode(StringComparison.Ordinal);
    public override string ToString()
    {
        if(Exp.Count==0)return "1";
        string Side(Func<int,bool> f,int sign)=>string.Join("*",Exp.Where(kv=>f(kv.Value)).SelectMany(kv=>Enumerable.Repeat(kv.Key,Math.Abs(kv.Value))));
        var num=Side(v=>v>0,1);var den=Side(v=>v<0,-1);
        return (num.Length==0?"1":num)+(den.Length==0?"":"/"+den);
    }
}

// ------------------------------------------------------------------------------------------------ expression syntax tree
public abstract record Node(int Pos);
public sealed record NumNode(int Pos,Q Value,Unit Unit):Node(Pos);
public sealed record RefNode(int Pos,string Name,IReadOnlyList<IndexExpr> Index):Node(Pos);       // parameter or variable
public sealed record BinNode(int Pos,char Op,Node L,Node R):Node(Pos);                             // + - *
public sealed record NegNode(int Pos,Node E):Node(Pos);
public sealed record SumNode(int Pos,IReadOnlyList<Binder> Over,Cond? Where,Node Body):Node(Pos);
public sealed record Binder(string Var,string Set);
/// <summary>Index expressions: a bound index variable with an optional integer shift (ordered sets: t-1), or a literal
/// element of a set ("p1", or an integer position).</summary>
public sealed record IndexExpr(string? Var,int Shift,string? Literal);
public abstract record Cond(int Pos);
public sealed record CmpCond(int Pos,IndexExpr L,string Op,IndexExpr R):Cond(Pos);
public sealed record AndCond(int Pos,Cond L,Cond R):Cond(Pos);
public sealed record OrCond(int Pos,Cond L,Cond R):Cond(Pos);
public sealed record NotCond(int Pos,Cond E):Cond(Pos);
public sealed record Relation(Node L,string Op,Node R);

/// <summary>Parser of the expression language. Grammar (linear, no host code, no functions):
///   relation := expr ("&lt;=" | "&gt;=" | "==") expr
///   expr     := term (("+"|"-") term)*
///   term     := factor ("*" factor)*
///   factor   := NUMBER ["[" UNIT "]"] | NAME ["[" index ("," index)* "]"] | "(" expr ")" | "-" factor
///             | "sum" "(" binder ("," binder)* ["where" cond] ")" term
///   binder   := NAME "in" NAME          index := NAME [("+"|"-") INT] | INT | STRING
///   cond     := conj ("or" conj)* ;  conj := atom ("and" atom)* ; atom := "not" atom | "(" cond ")" | index CMP index
/// Errors carry the character position; nothing is ever evaluated during parsing.</summary>
public sealed class ExprParser
{
    readonly string _s;int _p;
    ExprParser(string s){_s=s;}
    public static Relation ParseRelation(string s){var p=new ExprParser(s);var l=p.Expr();p.Ws();string op=p.Peek("<=")?"<=":p.Peek(">=")?">=":p.Peek("==")?"==":throw p.Err("expected <=, >= or ==");p._p+=2;var r=p.Expr();p.End();return new(l,op,r);}
    public static Node ParseExpr(string s){var p=new ExprParser(s);var e=p.Expr();p.End();return e;}
    public static Cond ParseCond(string s){var p=new ExprParser(s);var c=p.CondOr();p.End();return c;}
    public static Binder ParseBinder(string s){var p=new ExprParser(s);var b=p.Bind();p.End();return b;}

    FormatException Err(string m)=>new($"{m} at position {_p} in '{_s}'");
    void Ws(){while(_p<_s.Length&&char.IsWhiteSpace(_s[_p]))_p++;}
    bool Peek(string t){Ws();return string.CompareOrdinal(_s,_p,t,0,t.Length)==0;}
    bool Word(string w){Ws();if(Peek(w)&&(_p+w.Length>=_s.Length||!char.IsAsciiLetterOrDigit(_s[_p+w.Length])&&_s[_p+w.Length]!='_')){_p+=w.Length;return true;}return false;}
    void Eat(char c){Ws();if(_p>=_s.Length||_s[_p]!=c)throw Err($"expected '{c}'");_p++;}
    void End(){Ws();if(_p!=_s.Length)throw Err("unexpected text");}
    string Name(){Ws();int b=_p;if(_p<_s.Length&&(char.IsAsciiLetter(_s[_p])||_s[_p]=='_')){while(_p<_s.Length&&(char.IsAsciiLetterOrDigit(_s[_p])||_s[_p]=='_'))_p++;}if(b==_p)throw Err("expected a name");return _s[b.._p];}

    Node Expr()
    {
        var l=Term();
        while(true){Ws();if(_p<_s.Length&&(_s[_p]=='+'||_s[_p]=='-')){var op=_s[_p];int at=_p;_p++;l=new BinNode(at,op,l,Term());}else return l;}
    }
    Node Term()
    {
        var l=Factor();
        while(true){Ws();if(_p<_s.Length&&_s[_p]=='*'){int at=_p;_p++;l=new BinNode(at,'*',l,Factor());}else return l;}
    }
    Node Factor()
    {
        Ws();if(_p>=_s.Length)throw Err("expected a value");int at=_p;
        if(_s[_p]=='-'){_p++;return new NegNode(at,Factor());}
        if(_s[_p]=='('){_p++;var e=Expr();Eat(')');return e;}
        if(char.IsAsciiDigit(_s[_p]))
        {
            int b=_p;while(_p<_s.Length&&(char.IsAsciiDigit(_s[_p])||_s[_p]=='.'))_p++;
            var txt=_s[b.._p];if(txt.Count(c=>c=='.')>1||txt.EndsWith('.'))throw Err("malformed number");
            var q=Q.Parse(txt);var u=Unit.One;
            Ws();if(_p<_s.Length&&_s[_p]=='['){_p++;int ub=_p;while(_p<_s.Length&&_s[_p]!=']')_p++;if(_p>=_s.Length)throw Err("unterminated unit");u=Unit.Parse(_s[ub.._p]);_p++;}
            return new NumNode(at,q,u);
        }
        if(Word("sum"))
        {
            Eat('(');var bs=new List<Binder>{Bind()};Cond? where=null;
            while(true){Ws();if(_p<_s.Length&&_s[_p]==','){_p++;bs.Add(Bind());}else break;}
            if(Word("where"))where=CondOr();
            Eat(')');return new SumNode(at,bs,where,Term());   // the body is a product: sum(p in P) a[p] * x[p]
        }
        var name=Name();var idx=new List<IndexExpr>();
        Ws();if(_p<_s.Length&&_s[_p]=='['){_p++;idx.Add(Index());while(true){Ws();if(_p<_s.Length&&_s[_p]==','){_p++;idx.Add(Index());}else break;}Eat(']');}
        return new RefNode(at,name,idx);
    }
    Binder Bind(){var v=Name();if(!Word("in"))throw Err("expected 'in'");return new(v,Name());}
    IndexExpr Index()
    {
        Ws();if(_p>=_s.Length)throw Err("expected an index");
        if(_s[_p]=='"'){_p++;int b=_p;while(_p<_s.Length&&_s[_p]!='"')_p++;if(_p>=_s.Length)throw Err("unterminated string");var lit=_s[b.._p];_p++;return new(null,0,lit);}
        if(char.IsAsciiDigit(_s[_p])){int b=_p;while(_p<_s.Length&&char.IsAsciiDigit(_s[_p]))_p++;return new(null,0,_s[b.._p]);}
        var v=Name();Ws();
        if(_p<_s.Length&&(_s[_p]=='+'||_s[_p]=='-'))
        {
            var sign=_s[_p]=='-'?-1:1;_p++;Ws();int b=_p;while(_p<_s.Length&&char.IsAsciiDigit(_s[_p]))_p++;if(b==_p)throw Err("expected an integer shift");
            return new(v,sign*int.Parse(_s[b.._p],CultureInfo.InvariantCulture),null);
        }
        return new(v,0,null);
    }
    Cond CondOr(){var l=CondAnd();while(Word("or")){int at=_p;l=new OrCond(at,l,CondAnd());}return l;}
    Cond CondAnd(){var l=CondAtom();while(Word("and")){int at=_p;l=new AndCond(at,l,CondAtom());}return l;}
    Cond CondAtom()
    {
        Ws();int at=_p;
        if(Word("not"))return new NotCond(at,CondAtom());
        if(_p<_s.Length&&_s[_p]=='('){_p++;var c=CondOr();Eat(')');return c;}
        var l=Index();Ws();
        foreach(var op in new[]{"==","!=","<=",">=","<",">"})if(Peek(op)){_p+=op.Length;return new CmpCond(at,l,op,Index());}
        throw Err("expected a comparison");
    }
}
