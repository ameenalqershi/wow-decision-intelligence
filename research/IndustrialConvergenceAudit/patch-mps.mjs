import fs from 'node:fs';
let s=fs.readFileSync('candidate/Mps.cs','utf8');
function rep(a,b){if(!s.includes(a))throw Error(a);s=s.replace(a,b)}
rep('string? line;',`string? line;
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
        }`);
rep('if(f.Length==0)continue;','if(f.Length==0)continue;\n            if(ended)throw new FormatException("Content after ENDATA.");');
rep('section=f[0];\n                if(section=="OBJSENSE"&&f.Length>1)maximize=f[1].StartsWith("MAX",StringComparison.Ordinal);\n                if(section is "SOS" or "QUADOBJ" or "QMATRIX" or "QCMATRIX")throw new NotSupportedException("MPS section "+section);',`section=f[0];
                if(section is not ("NAME" or "OBJSENSE" or "ROWS" or "COLUMNS" or "RHS" or "RANGES" or "BOUNDS" or "ENDATA"))
                    throw new NotSupportedException("MPS section "+section);
                if(!sections.Add(section))throw new FormatException("Repeated section.");
                if(section=="OBJSENSE"&&f.Length==2)Sense(f[1]);
                else if(section!="NAME"&&f.Length!=1)throw new FormatException("Invalid section header.");
                if(section=="ENDATA"){ended=true;if(inInt)throw new FormatException("Unclosed integer marker.");}`);
rep('case "OBJSENSE":maximize=f[0].StartsWith("MAX",StringComparison.Ordinal);break;','case "OBJSENSE":if(f.Length!=1)throw new FormatException("Invalid sense");Sense(f[0]);break;');
rep('var t=char.ToUpperInvariant(f[0][0]);','if(f.Length!=2||f[0].Length!=1||!seenRows.Add(f[1]))throw new FormatException("Malformed or duplicate row.");\n                    var t=char.ToUpperInvariant(f[0][0]);');
rep('if(f[1]!=objRow)break;','if(f[1]!=objRow)throw new NotSupportedException("Multiple free rows.");');
rep('if(f.Length>=3&&f[1]=="\'MARKER\'"){inInt=f[2]=="\'INTORG\'";break;}','if(f.Length==3&&f[1]=="\'MARKER\'"){if(f[2]=="\'INTORG\'"&&!inInt)inInt=true;else if(f[2]=="\'INTEND\'"&&inInt)inInt=false;else throw new FormatException("Invalid integer marker");break;}\n                    if(f.Length is not (3 or 5))throw new FormatException("Incomplete column pair.");');
rep('else if(rowId.TryGetValue(f[k],out var ri))entries.Add((ri,c,v));','else if(rowId.TryGetValue(f[k],out var ri))entries.Add((ri,c,v));\n                        else throw new FormatException("Unknown column row.");');
rep('case "RHS":\n','case "RHS":\n                    PairRows(f,rhsNames,rhsRows);\n');
rep('case "RANGES":\n','case "RANGES":\n                    PairRows(f,rangeNames,rangeRows);\n                    if(rangeRows.Contains(objRow!))throw new FormatException("Objective range.");\n');
rep('var type=f[0];var col=colIndex[f[2]];','if(f.Length is not (3 or 4))throw new FormatException("Invalid bound.");\n                    boundNames.Add(f[1]);if(boundNames.Count!=1)throw new NotSupportedException("Multiple bound vectors.");\n                    var type=f[0];if(!colIndex.TryGetValue(f[2],out var col))throw new FormatException("Unknown bound column.");');
rep('case "ENDATA":break;','default:throw new FormatException("Unexpected section data.");');
rep('columnNames=new string[colIndex.Count];','if(!ended||objRow is null||!sections.Contains("ROWS")||!sections.Contains("COLUMNS")||sections.Contains("OBJSENSE")&&!senseSeen)throw new FormatException("Incomplete MPS.");\n        columnNames=new string[colIndex.Count];');
fs.writeFileSync('candidate/Mps.cs',s);
