using System.Globalization;
using System.IO.Compression;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace WowDi.IndustrialPlanning;

internal static class WorkbookRows
{
    internal static DateOnly Date(string text, bool date1904)
    {
        var serial = StudyWire.Number(text);
        Admission.Require(serial.IsInteger && serial >= (date1904 ? 0 : 1) && serial <= 3_000_000 &&
            (date1904 || serial != 60), "Invalid Excel calendar day.");
        int offset = (int)serial.N;
        var epoch = date1904 ? new DateOnly(1904,1,1) : new DateOnly(1899,12,31);
        if (!date1904 && offset > 60) offset--;
        if (offset > DateOnly.MaxValue.DayNumber - epoch.DayNumber) throw new StudyException("Excel date out of range.");
        return epoch.AddDays(offset);
    }

    internal static IEnumerable<string[]> Read(Stream stream, string name, Action<bool> calendar, CancellationToken token)
    {
        using (var zip = new ZipArchive(stream,ZipArchiveMode.Read,true))
        {
            long expanded = 0;
            Admission.Require(zip.Entries.Count <= 4096,"Workbook exceeds the package part limit.");
            foreach (var entry in zip.Entries)
            {
                expanded = checked(expanded + entry.Length);
                Admission.Require(expanded <= StudyWire.MaximumBytes,"Expanded workbook exceeds 128 MiB.");
            }
        }
        stream.Position = 0;
        using var book = SpreadsheetDocument.Open(stream,false,new OpenSettings { MaxCharactersInPart=StudyWire.MaximumBytes });
        var part = book.WorkbookPart ?? throw new StudyException("Missing workbook part.");
        var workbook = part.Workbook;
        calendar(workbook.WorkbookProperties?.Date1904?.Value ?? false);
        var sheets = workbook.Sheets?.Elements<Sheet>().Where(s => s.Name?.Value == name).ToArray() ?? [];
        if (sheets.Length != 1 || sheets[0].Id?.Value is not string link || part.GetPartById(link) is not WorksheetPart sheet)
            throw new StudyException("Unknown or ambiguous worksheet " + name + ".");
        var strings = part.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(RichText).ToArray() ?? [];
        using var reader = OpenXmlReader.Create(sheet);
        int width = 0;
        while (reader.Read())
        {
            if (!reader.IsStartElement || reader.ElementType != typeof(Row)) continue;
            token.ThrowIfCancellationRequested();
            var row = (Row)reader.LoadCurrentElement()!;
            var values = new List<string>();
            foreach (var cell in row.Elements<Cell>())
            {
                string? coordinate = cell.CellReference?.Value;
                int col = 0, p = 0;
                if (coordinate is null) col = values.Count + 1;
                else
                {
                    while (p < coordinate.Length && coordinate[p] is >= 'A' and <= 'Z')
                    {
                        col = col * 26 + coordinate[p++] - 'A' + 1;
                        Admission.Require(col <= 16384,"Worksheet column limit exceeded.");
                    }
                    Admission.Require(p > 0 && p < coordinate.Length && coordinate.AsSpan(p).IndexOfAnyExceptInRange('0','9') < 0,
                        "Invalid worksheet cell reference.");
                }
                Admission.Require(col > values.Count && col <= 16384,"Repeated or unordered worksheet cell.");
                while (values.Count < col - 1) values.Add("");
                if (cell.CellFormula is not null || cell.DataType?.Value == CellValues.Error)
                    throw new StudyException("Export calculated or error cells as verified values before importing worksheet " + name + ".");
                string raw = cell.CellValue?.Text ?? "";
                if (cell.DataType?.Value == CellValues.SharedString)
                {
                    if (!int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out int n) || n < 0 || n >= strings.Length)
                        throw new StudyException("Unknown workbook shared string.");
                    raw = strings[n];
                }
                else if (cell.DataType?.Value == CellValues.InlineString) raw = cell.InlineString is null ? "" : RichText(cell.InlineString);
                values.Add(raw);
            }
            if (values.All(v => v.Length == 0)) continue;
            if (width == 0) width = values.Count;
            if (values.Count > width && values.Skip(width).Any(v => v.Length > 0))
                throw new StudyException("Worksheet data extends beyond the header.");
            if (values.Count > width) values.RemoveRange(width,values.Count - width);
            while (values.Count < width) values.Add("");
            yield return values.ToArray();
        }
    }

    // Phonetic guides are separate metadata and must not become part of identifiers.
    private static string RichText(OpenXmlElement element) =>
        string.Concat(element.ChildElements.Select(e => e is Text t ? t.Text : e is Run r ? r.Text?.Text : null));
}
