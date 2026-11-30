using System.Globalization;
using System.Text;
using WowDi.Contracts;
namespace WowDi.Uadie.Factory.Verification;

// Flat, versioned UTF-8 CSV profile. The identity and shared resource columns
// are repeated explicitly on every product row; conflicting rows are refused.
// No formula evaluation, locale-dependent numbers or implicit missing values.
internal static class FactoryCsvSource
{
    internal const string Header="profile,tenantId,modelId,revisionId,periodOrigin,objectiveOffset,id,demand1,demand2,outsourceCap1,outsourceCap2,storage,batchCost1,batchCost2,outsourceCost1,outsourceCost2,holding,labor1,energy1,material1,labor2,energy2,material2,l1,e1,m1,l2,e2,m2,budget";
    internal static FactorySource Read(string text)
    {
        if(text.StartsWith('\uFEFF'))text=text[1..];
        if(text.Contains('\r'))text=text.Replace("\r\n","\n",StringComparison.Ordinal);
        if(text.Contains('\r'))throw Error("Invalid line ending.");
        var lines=text.Split('\n');int length=lines.Length;
        if(length>0&&lines[length-1].Length==0)length--;
        if(length<2||length>17)throw Error("Expected one header and one to sixteen product rows.");
        if(!Parse(lines[0]).SequenceEqual(Header.Split(','),StringComparer.Ordinal))throw Error("Unexpected columns or order.");
        string[]? first=null;var products=new List<FactoryProduct>();
        for(int i=1;i<length;i++)
        {
            var row=Parse(lines[i]);if(row.Length!=30)throw Error("Incorrect column count.");
            if(row.Any(x=>x.Length==0||x.Length>256||x.Any(char.IsControl)))throw Error("Empty or invalid cell.");
            first??=row;
            for(int j=0;j<6;j++)if(row[j]!=first[j])throw Error("Conflicting model metadata.");
            for(int j=23;j<30;j++)if(row[j]!=first[j])throw Error("Conflicting shared resource limits.");
            int N(int j)=>int.TryParse(row[j],NumberStyles.None,CultureInfo.InvariantCulture,out int n)&&n.ToString(CultureInfo.InvariantCulture)==row[j]?n:throw Error("Expected canonical nonnegative integer.");
            products.Add(new(row[6],N(7),N(8),N(9),N(10),N(11),N(12),N(13),N(14),N(15),N(16),N(17),N(18),N(19),N(20),N(21),N(22)));
            for(int j=23;j<30;j++)_=N(j);
        }
        var f=first!;int Limit(int j)=>int.Parse(f[j],NumberStyles.None,CultureInfo.InvariantCulture);
        return new(f[0],f[1],f[2],f[3],f[4],f[5],products.ToArray(),new(Limit(23),Limit(24),Limit(25),Limit(26),Limit(27),Limit(28),Limit(29)));
    }
    private static string[] Parse(string line)
    {
        // Supported quoting is RFC-style cell quoting with doubled quotes.
        // Embedded newlines are outside this explicitly line-oriented profile.
        var cells=new List<string>();int i=0;
        while(true)
        {
            var cell=new StringBuilder();
            if(i<line.Length&&line[i]=='"')
            {
                i++;bool ended=false;
                while(i<line.Length)
                {
                    char c=line[i++];
                    if(c!='"'){cell.Append(c);continue;}
                    if(i<line.Length&&line[i]=='"'){cell.Append('"');i++;continue;}
                    ended=true;break;
                }
                if(!ended||i<line.Length&&line[i]!=',')throw Error("Invalid quoted cell.");
            }
            else
            {
                while(i<line.Length&&line[i]!=',')
                {if(line[i]=='"')throw Error("Unexpected quote.");cell.Append(line[i++]);}
            }
            cells.Add(cell.ToString());
            if(i==line.Length)return cells.ToArray();
            i++;
        }
    }
    private static ContractException Error(string message)=>new("factory.source.csv",message);
}
