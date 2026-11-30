using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;

public sealed record CsvTable(string Kind, string File, Dictionary<string,string> Columns,
    Dictionary<string,string>? Constants = null, string Delimiter = ",", string DateFormat = "yyyy-MM-dd",
    string DecimalMark = ".", string? Sheet = null);
public sealed record CsvManifest(string Schema, string TenantId, string ModelId, string RevisionId,
    CsvTable[] Tables, string? Currency = null);

public static class ErpImport
{
    private static readonly Dictionary<string,string[]> Fields = new()
    {
        ["orders"] = ["id","item","unit","day","quantity","site","minimumDelivery","shortfallPenalty"],
        ["activities"] = ["id","kind","day","maximum","minimum","integer","costsKnown"],
        ["flows"] = ["activity","item","unit","day","amount","site"],
        ["uses"] = ["activity","resource","unit","day","amount"],
        ["costs"] = ["activity","category","rate"],
        ["capacities"] = ["resource","unit","day","limit"],
        ["budgets"] = ["id","limit","from","through"],
        ["budgetCategories"] = ["budget","category"]
    };
    private sealed record Draft(string Id, string Kind, DateOnly Day, Q Max, Q Min, bool Integral, bool Known);
    private sealed record BudgetDraft(string Id, Q Limit, DateOnly? From, DateOnly? Through);

    public static byte[] Import(string manifestPath, CancellationToken token = default)
    {
        var path = Path.GetFullPath(manifestPath);
        var manifest = StudyWire.Decode<CsvManifest>(StudyWire.ReadFile(path));
        Admission.Require(manifest.Schema is "wowdi.industrial-csv/1" or "wowdi.industrial-erp/1" && manifest.Tables is { Length: > 0 }, "Invalid CSV mapping manifest.");
        var orders = new List<Order>();
        var activities = new List<Draft>(); var capacities = new List<Capacity>(); var budgets = new List<BudgetDraft>();
        var flows = new Dictionary<string,List<Flow>>(); var uses = new Dictionary<string,List<Use>>();
        var costs = new Dictionary<string,Dictionary<string,Q>>(); var categories = new Dictionary<string,List<string>>();
        long totalBytes = 0;
        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in manifest.Tables)
        {
            token.ThrowIfCancellationRequested();
            if (t is null || !Fields.TryGetValue(t.Kind,out var legal)) throw new StudyException("Unknown ERP table.");
            Admission.Require(t.Delimiter is "," or ";" or "\t" && t.DecimalMark is "." or "," &&
                t.DateFormat is "yyyy-MM-dd" or "dd/MM/yyyy" or "MM/dd/yyyy" or "yyyyMMdd" or "excel-serial", "Invalid CSV format declaration.");
            var constants = t.Constants ?? [];
            Admission.Require(t.Columns.Count > 0 && t.Columns.Keys.Concat(constants.Keys).All(k => legal.Contains(k)) &&
                !t.Columns.Keys.Intersect(constants.Keys).Any(), "Invalid canonical column or conflicting constant in " + t.Kind + ".");
            if (string.IsNullOrWhiteSpace(t.File) || Path.IsPathRooted(t.File) || t.File.Split('/','\\').Any(p => p is "" or "." or ".."))
                throw new StudyException("Expected a relative CSV file under the manifest directory.");
            var csvPath = Path.GetDirectoryName(path)!;
            foreach (var segment in t.File.Split('/','\\'))
            {
                csvPath = Path.Combine(csvPath,segment);
                if ((File.GetAttributes(csvPath) & FileAttributes.ReparsePoint) != 0) throw new StudyException("Linked ERP file paths are unsupported.");
            }
            using var stream = new FileStream(csvPath,FileMode.Open,FileAccess.Read,FileShare.Read);
            if (files.Add(csvPath)) totalBytes += stream.Length;
            Admission.Require(totalBytes <= StudyWire.MaximumBytes,"ERP input bundle exceeds 128 MiB.");
            bool workbook = t.Sheet is not null;
            Admission.Require(workbook ? manifest.Schema == "wowdi.industrial-erp/1" && Path.GetExtension(csvPath).Equals(".xlsx",StringComparison.OrdinalIgnoreCase) && t.DecimalMark == "."
                : !Path.GetExtension(csvPath).Equals(".xlsx",StringComparison.OrdinalIgnoreCase) && t.DateFormat != "excel-serial", "Declare the XLSX sheet, date convention and raw decimal point.");
            bool date1904 = false;
            using var records = (workbook ? WorkbookRows.Read(stream,t.Sheet!,flag => date1904 = flag,token) : CsvRows(stream,t)).GetEnumerator();
            if (!records.MoveNext()) throw new StudyException("Missing header in " + t.File + ".");
            var header = records.Current;
            Admission.Require(header.All(h => !string.IsNullOrWhiteSpace(h)) && header.Distinct().Count() == header.Length, "Empty or duplicate ERP header.");
            var mapped = new Dictionary<string,int>();
            foreach (var (field,source) in t.Columns)
            {
                int index = Array.IndexOf(header,source);
                Admission.Require(index >= 0,"Missing ERP header " + source + " in " + t.File + ".");
                mapped.Add(field,index);
            }
            long line = 1;
            while (records.MoveNext())
            {
                token.ThrowIfCancellationRequested();
                line++;
                var cells = records.Current;
                Admission.Require(cells.Length == header.Length,"Column count mismatch in " + t.File + " at line " + line + ".");
                string? Get(string key) => (mapped.TryGetValue(key,out int i) ? cells[i] : constants.GetValueOrDefault(key)) is {Length: > 0} value ? value : null;
                string Text(string key) => Get(key) ?? throw new StudyException("Missing " + t.Kind + "." + key + " on line " + line + ".");
                Q Number(string value)
                {
                    if (t.DecimalMark == "," && value.Contains('.')) throw new StudyException("Unexpected decimal mark on line " + line + ".");
                    return StudyWire.Number(t.DecimalMark == "," ? value.Replace(',','.') : value);
                }
                Q? OptionalNumber(string key) => Get(key) is string raw ? Number(raw) : null;
                Q N(string key) => Number(Text(key));
                DateOnly Date(string key)
                {
                    string raw = Text(key);
                    if (t.DateFormat == "excel-serial") return WorkbookRows.Date(raw,date1904);
                    return DateOnly.TryParseExact(raw,t.DateFormat,CultureInfo.InvariantCulture,DateTimeStyles.None,out var day)
                        ? day : throw new StudyException("Invalid " + key + " on row " + line + ".");
                }
                bool Flag(string key) => Get(key) switch { null or "false" or "0" => false, "true" or "1" => true, _ => throw new StudyException("Invalid " + key + " on line " + line + ".") };
                string Site() => Get("site") ?? "default";
                switch (t.Kind)
                {
                    case "orders": orders.Add(new(Text("id"),Text("item"),Text("unit"),Date("day"),N("quantity"),Site(),OptionalNumber("minimumDelivery"),OptionalNumber("shortfallPenalty"))); break;
                    case "capacities": capacities.Add(new(Text("resource"),Text("unit"),Date("day"),N("limit"))); break;
                    case "activities": activities.Add(new(Text("id"),Text("kind"),Date("day"),N("maximum"),OptionalNumber("minimum") ?? 0,Flag("integer"),Flag("costsKnown"))); break;
                    case "flows": Append(flows,Text("activity"),new Flow(Text("item"),Text("unit"),Date("day"),N("amount"),Site())); break;
                    case "uses": Append(uses,Text("activity"),new Use(Text("resource"),Text("unit"),Date("day"),N("amount"))); break;
                    case "costs":
                        string id = Text("activity");
                        if (!costs.TryGetValue(id,out var rates)) costs[id] = rates = [];
                        Admission.Require(rates.TryAdd(Text("category"),N("rate")),"Repeated activity cost category.");
                        break;
                    case "budgets": budgets.Add(new(Text("id"),N("limit"),Get("from") is null ? null : Date("from"),Get("through") is null ? null : Date("through"))); break;
                    case "budgetCategories": Append(categories,Text("budget"),Text("category")); break;
                }
            }
        }
        var activeIds = activities.Select(a => a.Id).ToHashSet();
        var budgetIds = budgets.Select(b => b.Id).ToHashSet();
        Admission.Require(flows.Keys.Concat(uses.Keys).Concat(costs.Keys).All(activeIds.Contains) && categories.Keys.All(budgetIds.Contains),
            "ERP child row references an unknown activity or budget.");
        bool planning = manifest.Tables.Any(t => t.Kind == "activities");
        Admission.Require(planning || manifest.Tables.All(t => t.Kind == "orders"), "Expected an activities table for planning data.");
        var plan = planning ? new ProductionPlan(activities.Select(a => new Activity(a.Id,a.Kind,a.Day,a.Max,
            flows.GetValueOrDefault(a.Id)?.ToArray() ?? [],a.Min,a.Integral,uses.GetValueOrDefault(a.Id)?.ToArray(),
            costs.TryGetValue(a.Id,out var rates) ? rates : a.Known ? [] : null)).ToArray(),capacities.ToArray(),
            budgets.Select(b => new Budget(b.Id,categories.GetValueOrDefault(b.Id)?.ToArray() ?? [],b.Limit,b.From,b.Through)).ToArray()) : null;
        var data = new StudyData(StudyWire.Version,manifest.TenantId,manifest.ModelId,manifest.RevisionId,orders.ToArray(),manifest.Currency,plan);
        Admission.Check(data);
        var result = StudyWire.Encode(data);
        Admission.Require(result.Length <= StudyWire.MaximumBytes,"Normalized study exceeds 128 MiB.");
        return result;
    }

    private static IEnumerable<string[]> CsvRows(Stream stream, CsvTable table)
    {
        using var parser = new TextFieldParser(stream,new UTF8Encoding(false,true),true)
        { TextFieldType=FieldType.Delimited, HasFieldsEnclosedInQuotes=true, TrimWhiteSpace=false };
        parser.SetDelimiters(table.Delimiter);
        while (!parser.EndOfData)
        {
            string[]? cells;
            try { cells = parser.ReadFields(); }
            catch (MalformedLineException) { throw new StudyException("Malformed CSV on line " + parser.ErrorLineNumber + " in " + table.File + "."); }
            catch (DecoderFallbackException) { throw new StudyException("Invalid character encoding in " + table.File + "."); }
            if (cells is not null) yield return cells;
        }
    }

    private static void Append<T>(Dictionary<string,List<T>> rows, string parent, T row)
    {
        if (!rows.TryGetValue(parent,out var list)) rows[parent] = list = [];
        list.Add(row);
    }
}
