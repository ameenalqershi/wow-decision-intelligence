import fs from 'node:fs';
function edit(file, replacements) {
 let s=fs.readFileSync(file,'utf8');
 for(const [a,b] of replacements) {if(!s.includes(a))throw Error('missing '+a);s=s.replace(a,b);}
 fs.writeFileSync(file,s);
}
edit('candidate/Q.cs',[
 ['public BigInteger D {get;}','private readonly BigInteger denominator;\n    public BigInteger D => denominator.IsZero ? BigInteger.One : denominator;'],
 ['N=n;D=d;','N=n;denominator=d;'],
 ['n.GetBitLength()>MaxBits','BigInteger.Abs(n).GetBitLength()>MaxBits'],
 ['?new(a.N+b.N,BigInteger.One,true):','?Of(a.N+b.N,BigInteger.One):'],
 ['?new(a.N-b.N,BigInteger.One,true):','?Of(a.N-b.N,BigInteger.One):'],
 ['?new(a.N*b.N,BigInteger.One,true):','?Of(a.N*b.N,BigInteger.One):'],
 ['s=s.Trim();','s=s.Trim();\n        if(s.Length>2500)throw new OverflowException("Rational token too long.");'],
 ['if(Math.Abs(exp)>1000)','if(exp < -1000 || exp > 1000)'],
 ['if(dot>=0){exp-=s.Length-dot-1;s=s.Remove(dot,1);}','if(dot>=0){exp-=s.Length-dot-1;s=s.Remove(dot,1);}\n        if(exp < -1234 || exp > 1234)throw new OverflowException("Decimal scale too large.");']
]);
edit('candidate/SafeBound.cs',[
 ['if(y.Length!=m.Rows)throw new ArgumentException("multiplier length");',`m.Validate();
        if(y.Length!=m.Rows)throw new ArgumentException("multiplier length");
        if(box is {} proposed)
        {
            if(proposed.Lower.Length!=m.Columns||proposed.Upper.Length!=m.Columns)
                throw new ArgumentException("box length");
            var proven=ImpliedBounds(m,8);
            for(int j=0;j<m.Columns;j++)
            {
                if(proposed.Lower[j] is {} l && (proven.Lower[j] is not {} pl || l>pl))
                    throw new ArgumentException("unproved lower bound");
                if(proposed.Upper[j] is {} u && (proven.Upper[j] is not {} pu || u<pu))
                    throw new ArgumentException("unproved upper bound");
                if(proposed.Lower[j] is {} lo && proposed.Upper[j] is {} hi && lo>hi)
                    throw new ArgumentException("contradictory box");
            }
        }`]
]);
