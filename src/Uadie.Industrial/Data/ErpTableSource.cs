using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using WowDi.Research.Sparse;

namespace WowDi.IndustrialPlanning;

public sealed record CsvTable(string Kind, string File, Dictionary<string,string> Columns,
    Dictionary<string,string>? Constants = null, string Delimiter = ",", string DateFormat = "yyyy-MM-dd",
    string DecimalMark = ".", string? Sheet = null, string? ClockFormat = null);

internal sealed class ErpFields(string required, string optional = "")
{
    private readonly string[] requiredFields = required.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    private readonly HashSet<string> allowed = (required + " " + optional)
        .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    public void Check(CsvTable table, Dictionary<string,string> constants)
    {
        var keys = table.Columns.Keys.Concat(constants.Keys).ToHashSet(StringComparer.Ordinal);
        Admission.Require(table.Columns.Count > 0 && keys.IsSubsetOf(allowed) && requiredFields.All(keys.Contains) &&
            !table.Columns.Keys.Intersect(constants.Keys).Any(), "Missing, unknown or conflicting field mapping for " + table.Kind + ".");
    }
}

internal sealed class ErpRow(CsvTable table, Dictionary<string,int> columns, Dictionary<string,string> constants,
    string[] cells, bool date1904, long row)
{
    public string? Value(string key) =>
        (columns.TryGetValue(key, out int i) ? cells[i] : constants.GetValueOrDefault(key)) is { Length: > 0 } value ? value : null;
    public ErpCellSource CellSource(string key) => new(table.File.Replace('\\','/'), row, table.Sheet, table.Columns.GetValueOrDefault(key));
    public bool Mapped(string key) => columns.ContainsKey(key) || constants.ContainsKey(key);
    public string Text(string key) => Value(key) ?? throw Error(key, "Missing");
    private StudyException Error(string key, string reason) =>
        new($"{reason} {table.Kind}.{key} in {table.File} ({table.Sheet ?? "CSV"}, row {row}).");

    public Q Number(string key)
    {
        string raw = Text(key);
        if (table.DecimalMark == "," && raw.Contains('.')) throw Error(key, "Unexpected decimal mark for");
        return StudyWire.Number(table.DecimalMark == "," ? raw.Replace(',', '.') : raw);
    }
    public Q? OptionalNumber(string key) => Value(key) is null ? null : Number(key);
    public DateOnly Date(string key)
    {
        string raw = Text(key);
        if (table.DateFormat == "excel-serial") return WorkbookRows.Date(raw, date1904);
        return DateOnly.TryParseExact(raw, table.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day : throw Error(key, "Invalid date for");
    }
    public DateOnly? OptionalDate(string key) => Value(key) is null ? null : Date(key);
    public bool Flag(string key) => Value(key) switch
    {
        null or "false" or "0" => false, "true" or "1" => true, _ => throw Error(key, "Invalid flag for")
    };
    public int Int(string key) => checked((int)Whole(Number(key), key));
    public long Whole(Q value, string key) =>
        value.IsInteger && value >= long.MinValue && value <= long.MaxValue
            ? (long)value.N : throw Error(key, "Expected an exact whole number for");

    public int SecondsFrom(string key, DateTimeOffset origin)
    {
        if (table.ClockFormat is null or "offset-seconds") return Int(key);
        if (table.ClockFormat == "excel-utc")
        {
            Q serial = Number(key);
            var whole = serial.Floor();
            var day = WorkbookRows.Date(whole.ToString(CultureInfo.InvariantCulture), date1904);
            var midnight = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            Q fractionSeconds = (serial - Q.Of(whole, 1)) * 86400;
            long ticks = (midnight - origin).Ticks;
            return checked((int)Whole(Q.Of(ticks, TimeSpan.TicksPerSecond) + fractionSeconds, key));
        }
        return checked((int)Whole(Q.Of((Timestamp(Text(key)) - origin).Ticks, TimeSpan.TicksPerSecond), key));
    }

    public static DateTimeOffset Timestamp(string raw)
    {
        string[] formats = ["yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss'Z'"];
        if (!DateTimeOffset.TryParseExact(raw, formats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var instant))
            throw new StudyException("Expected an ISO timestamp with seconds and an explicit UTC offset.");
        return instant;
    }
}

internal sealed class ErpTableSource(string manifestPath, bool allowWorkbook, bool scheduling, CancellationToken token)
{
    private readonly string directory = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
    private readonly SortedDictionary<string,(byte[] Data, ErpFileIdentity Identity)> files = new(StringComparer.Ordinal);
    private long bytesRead;

    private (byte[] Data, ErpFileIdentity Identity) Snapshot(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 1024 || Path.IsPathRooted(name) || name.Any(char.IsControl) ||
            name.Split('/','\\').Any(p => p is "" or "." or ".."))
            throw new StudyException("Expected a relative file under the ERP manifest directory.");
        string relative = name.Replace('\\','/');
        if (files.TryGetValue(relative, out var existing)) return existing;
        Admission.Require(files.Count < 4096, "ERP file count exceeds limit.");
        var path = directory;
        foreach (var segment in relative.Split('/'))
        {
            path = Path.Combine(path, segment);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new StudyException("Linked ERP file paths are unsupported.");
        }
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long size = file.Length;
        Admission.Require(size <= StudyWire.MaximumBytes - bytesRead, "ERP bundle exceeds 128 MiB.");
        var bytes = new byte[(int)size];
        for (int offset = 0; offset < bytes.Length; offset += 65536)
        {
            token.ThrowIfCancellationRequested();
            file.ReadExactly(bytes.AsSpan(offset, Math.Min(65536, bytes.Length - offset)));
        }
        Admission.Require(file.ReadByte() == -1, "ERP file changed while reading.");
        bytesRead += size;
        var snapshot = (bytes, new ErpFileIdentity(relative, StudyWire.Hash(bytes), size));
        files.Add(relative, snapshot);
        return snapshot;
    }

    public void Read(CsvTable[] tables, Dictionary<string,ErpFields> fields, Action<string,ErpRow> consume)
    {
        token.ThrowIfCancellationRequested();
        Admission.Require(tables is { Length: > 0 and <= 4096 }, "Invalid number of mapped ERP tables.");
        foreach (var table in tables)
        {
            token.ThrowIfCancellationRequested();
            if (table is null || !fields.TryGetValue(table.Kind, out var contract)) throw new StudyException("Unknown ERP table.");
            var constants = table.Constants ?? [];
            contract.Check(table, constants);
            bool workbook = table.Sheet is not null;
            bool xlsx = Path.GetExtension(table.File).Equals(".xlsx", StringComparison.OrdinalIgnoreCase);
            Admission.Require(table.Delimiter is "," or ";" or "\t" && table.DecimalMark is "." or "," &&
                table.DateFormat is "yyyy-MM-dd" or "dd/MM/yyyy" or "MM/dd/yyyy" or "yyyyMMdd" or "excel-serial" &&
                (workbook ? allowWorkbook && xlsx && table.DecimalMark == "." : !xlsx && table.DateFormat != "excel-serial") &&
                (table.ClockFormat is null || scheduling && (table.ClockFormat is "offset-seconds" or "iso-offset" || workbook && table.ClockFormat == "excel-utc")),
                "Invalid ERP worksheet, date, clock or numeric format declaration.");
            using var stream = new MemoryStream(Snapshot(table.File).Data, writable:false);
            bool date1904 = false;
            using var records = (workbook ? WorkbookRows.Read(stream, table.Sheet!, flag => date1904 = flag, token) : CsvRows(stream, table)).GetEnumerator();
            if (!records.MoveNext()) throw new StudyException("Missing header in " + table.File + ".");
            var header = records.Current;
            Admission.Require(header.All(h => !string.IsNullOrWhiteSpace(h)) && header.Distinct(StringComparer.Ordinal).Count() == header.Length, "Empty or duplicate ERP header.");
            var mapped = new Dictionary<string,int>(StringComparer.Ordinal);
            foreach (var (key, name) in table.Columns)
            {
                int index = Array.IndexOf(header, name);
                Admission.Require(index >= 0, "Missing ERP header " + name + " in " + table.File + ".");
                mapped.Add(key, index);
            }
            long row = 1;
            while (records.MoveNext())
            {
                token.ThrowIfCancellationRequested();
                row++;
                var cells = records.Current;
                Admission.Require(cells.Length == header.Length, $"Column count mismatch in {table.File} at row {row}.");
                consume(table.Kind, new(table, mapped, constants, cells, date1904, row));
            }
        }
    }

    public ErpOrigin Origin(string importer, byte[] manifest, ErpFileIdentity[]? expected,
        UnitConversion[]? units = null, CurrencyConversion[]? currencies = null)
    {
        token.ThrowIfCancellationRequested();
        var identities = files.Values.Select(x => x.Identity).ToArray();
        if (expected is not null)
            Admission.Require(expected.Length == identities.Length && expected.All(e => e is not null) &&
                expected.OrderBy(e => e.Path, StringComparer.Ordinal).SequenceEqual(identities),
                "The ERP file set differs from its declared paths, byte counts or SHA-256 pins.");
        return new(importer, StudyWire.Hash(manifest), identities, units, currencies);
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
}
