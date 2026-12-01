using WowDi.Research.Sparse;
namespace IndustrialGeneralMath;
internal static class ExactToken
{
    internal static Q Parse(string s,bool fraction)
    {
        if(s.Length is 0 or >2500)throw new FormatException("number length");
        int p=0;
        bool Digit()=>p<s.Length&&s[p] is >= '0' and <= '9';
        int Digits(){int start=p;while(Digit())p++;return p-start;}
        void Sign(){if(p<s.Length&&s[p] is '+' or '-')p++;}
        Sign();int whole=Digits();
        if(fraction&&p<s.Length&&s[p]=='/')
        {
            p++;if(whole==0||Digits()==0||p!=s.Length)throw new FormatException("fraction grammar");
            return Q.Parse(s);
        }
        int frac=0;
        if(p<s.Length&&s[p]=='.'){p++;frac=Digits();}
        if(whole+frac==0)throw new FormatException("mantissa");
        if(p<s.Length&&s[p] is 'e' or 'E'){p++;Sign();if(Digits()==0)throw new FormatException("exponent");}
        if(p!=s.Length)throw new FormatException("numeric grammar");
        return Q.Parse(s);
    }
}
