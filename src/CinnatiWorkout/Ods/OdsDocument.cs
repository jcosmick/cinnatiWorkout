using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace CinnatiWorkout.Ods;

/// <summary>
/// Accesso minimale al primo foglio di un file .ods, modificando direttamente content.xml
/// così stili, bordi e impaginazione restano quelli del file originale.
/// </summary>
public sealed class OdsDocument
{
    public static readonly XNamespace TableNs = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    public static readonly XNamespace OfficeNs = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    public static readonly XNamespace TextNs = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    public static readonly XNamespace CalcExtNs = "urn:org:documentfoundation:names:experimental:calc:xmlns:calcext:1.0";
    public static readonly XNamespace StyleNs = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    public static readonly XNamespace FoNs = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";

    public const int MaxColumns = 32;
    const int ExtraRows = 40;

    static readonly XName RowName = TableNs + "table-row";
    static readonly XName CellName = TableNs + "table-cell";
    static readonly XName CoveredCellName = TableNs + "covered-table-cell";
    static readonly XName RowsRepeated = TableNs + "number-rows-repeated";
    static readonly XName ColumnsRepeated = TableNs + "number-columns-repeated";
    static readonly XName ColumnsSpanned = TableNs + "number-columns-spanned";
    static readonly XName StyleName = TableNs + "style-name";
    static readonly XName Paragraph = TextNs + "p";

    static readonly XName[] ValueAttributes =
    [
        OfficeNs + "value-type", CalcExtNs + "value-type", OfficeNs + "value", OfficeNs + "date-value",
        OfficeNs + "time-value", OfficeNs + "boolean-value", OfficeNs + "string-value", TableNs + "formula",
    ];

    readonly XDocument _content;

    public string FilePath { get; }
    XElement Table { get; }

    OdsDocument(string path, XDocument content)
    {
        FilePath = path;
        _content = content;
        Table = content.Descendants(TableNs + "table").FirstOrDefault()
            ?? throw new InvalidDataException("Il file non contiene fogli.");
        ExpandRepeats();
    }

    public static OdsDocument Load(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("content.xml")
            ?? throw new InvalidDataException("Il file non è un foglio di calcolo ODS valido.");
        using var stream = entry.Open();
        return new OdsDocument(path, XDocument.Load(stream, LoadOptions.PreserveWhitespace));
    }

    public List<XElement> Rows => Table.Descendants(RowName).ToList();

    /// <summary>content.xml in memoria (con le modifiche non ancora salvate).</summary>
    internal XDocument Content => _content;
    internal XElement TableElement => Table;

    /// <summary>Un'altra parte XML del file così com'è sul disco (es. "styles.xml"), o null se manca.</summary>
    internal XDocument? ReadPart(string name)
    {
        using var zip = ZipFile.OpenRead(FilePath);
        var entry = zip.GetEntry(name);
        if (entry == null) return null;
        using var stream = entry.Open();
        return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
    }

    /// <summary>Elemento XML della cella (anche coperta) alla colonna indicata.</summary>
    internal XElement CellElement(XElement row, int col) => Cell(row, col);

    internal static bool IsCovered(XElement cell) => cell.Name == CoveredCellName;

    /// <summary>Contenitore degli stili automatici di content.xml (creato se manca).</summary>
    internal XElement AutomaticStyles
    {
        get
        {
            var styles = _content.Root!.Element(OfficeNs + "automatic-styles");
            if (styles != null) return styles;
            styles = new XElement(OfficeNs + "automatic-styles");
            var body = _content.Root.Element(OfficeNs + "body");
            if (body != null) body.AddBeforeSelf(styles);
            else _content.Root.Add(styles);
            return styles;
        }
    }

    public string GetText(XElement row, int col) => ReadText(Cell(row, col));

    public void SetText(XElement row, int col, string? value)
    {
        var cell = Cell(row, col);
        if (cell.Name == CoveredCellName) return;
        value = (value ?? "").Replace("\r", "").TrimEnd();
        if (ReadText(cell) == value) return;

        ClearCell(cell);
        if (value.Length == 0) return;
        cell.SetAttributeValue(OfficeNs + "value-type", "string");
        cell.SetAttributeValue(CalcExtNs + "value-type", "string");
        foreach (var line in value.Split('\n')) cell.Add(BuildParagraph(line));
    }

    /// <summary>Prima cella non vuota della riga (colonna e testo), oppure (-1, null).</summary>
    public (int Column, string? Text) FirstText(XElement row)
    {
        var cells = Cells(row);
        for (int c = 0; c < cells.Count && c < MaxColumns; c++)
        {
            var text = ReadText(cells[c]).Trim();
            if (text.Length > 0) return (c, text);
        }
        return (-1, null);
    }

    public bool IsEmpty(XElement row) => FirstText(row).Text is null;

    public int ColumnSpan(XElement row, int col) => (int?)Cell(row, col).Attribute(ColumnsSpanned) ?? 1;

    public string? CellStyle(XElement row, int col) => (string?)Cell(row, col).Attribute(StyleName);

    /// <summary>Inserisce dopo <paramref name="anchor"/> una copia di <paramref name="template"/>.</summary>
    public XElement CloneRowAfter(XElement anchor, XElement template, bool clearText)
    {
        var row = new XElement(template);
        row.Attribute(RowsRepeated)?.Remove();
        if (clearText)
            foreach (var cell in Cells(row)) ClearCell(cell);
        anchor.AddAfterSelf(row);
        return row;
    }

    /// <summary>Unisce <paramref name="span"/> celle a partire da <paramref name="col"/> (le successive diventano "coperte").</summary>
    public void MergeAcross(XElement row, int col, int span)
    {
        if (span <= 1) return;
        var first = Cell(row, col);
        first.SetAttributeValue(ColumnsSpanned, span);
        first.SetAttributeValue(TableNs + "number-rows-spanned", 1);
        for (int i = 1; i < span; i++)
        {
            var cell = Cell(row, col + i);
            ClearCell(cell);
            cell.Attribute(ColumnsSpanned)?.Remove();
            cell.Attribute(TableNs + "number-rows-spanned")?.Remove();
            cell.Name = CoveredCellName;
        }
    }

    /// <summary>
    /// Toglie la cella alla colonna <paramref name="col"/> dandone lo spazio alla cella (o cella unita) alla sua
    /// sinistra: questa si allarga e la cella tolta diventa "coperta", senza testo. Le colonne del foglio non cambiano.
    /// </summary>
    /// <returns>false se a sinistra non c'è una cella da allargare (la riga resta com'è).</returns>
    public bool MergeIntoLeft(XElement row, int col)
    {
        if (col <= 0) return false;
        var cells = Cells(row);
        if (col >= cells.Count || cells[col].Name == CoveredCellName) return false;

        int start = col - 1;
        while (start > 0 && cells[start].Name == CoveredCellName) start--;
        var left = cells[start];
        if (left.Name == CoveredCellName) return false;
        int leftSpan = (int?)left.Attribute(ColumnsSpanned) ?? 1;
        if (start + leftSpan != col) return false;
        if (((int?)left.Attribute(TableNs + "number-rows-spanned") ?? 1) > 1) return false;
        if (((int?)cells[col].Attribute(TableNs + "number-rows-spanned") ?? 1) > 1) return false;

        var removed = cells[col];
        int removedSpan = (int?)removed.Attribute(ColumnsSpanned) ?? 1;
        left.SetAttributeValue(ColumnsSpanned, leftSpan + removedSpan);
        left.SetAttributeValue(TableNs + "number-rows-spanned", 1);
        ClearCell(removed);
        removed.Attribute(ColumnsSpanned)?.Remove();
        removed.Attribute(TableNs + "number-rows-spanned")?.Remove();
        removed.Name = CoveredCellName;
        return true;
    }

    /// <summary>true se la prima cella della riga ha del testo o è l'inizio di un'unione (senza aggiungere celle alla riga).</summary>
    internal static bool StartsWithContent(XElement row)
    {
        var first = row.Elements().FirstOrDefault(IsCell);
        return first != null && first.Name == CellName
               && (ReadText(first).Length > 0 || ((int?)first.Attribute(ColumnsSpanned) ?? 1) > 1);
    }

    /// <summary>
    /// Sposta la prima cella della riga (testo, stile, unione) di una colonna a destra, lasciando in colonna A una cella
    /// vuota senza stile. Le celle dalla terza colonna in poi non si muovono: un'unione perde la sua prima colonna,
    /// una cella singola prende il posto della cella vuota accanto.
    /// </summary>
    /// <param name="dryRun">true per controllare soltanto se si può fare.</param>
    /// <returns>false se non si può (la riga resta com'è): unione su più righe, o cella accanto non vuota.</returns>
    internal bool ShiftFirstCellRight(XElement row, bool dryRun)
    {
        var cells = Cells(row);
        if (cells.Count < 2 || cells[0].Name != CellName) return false;
        var first = cells[0];
        var next = cells[1];
        if (((int?)first.Attribute(TableNs + "number-rows-spanned") ?? 1) > 1) return false;
        int span = (int?)first.Attribute(ColumnsSpanned) ?? 1;
        bool fits = span > 1
            ? next.Name == CoveredCellName
            : next.Name == CellName && !next.HasElements && ((int?)next.Attribute(ColumnsSpanned) ?? 1) == 1
              && Repeat(next, ColumnsRepeated) == 1 && ReadText(next).Length == 0;
        if (!fits || dryRun) return fits;

        next.Remove();
        if (span > 2) first.SetAttributeValue(ColumnsSpanned, span - 1);
        else
        {
            first.Attribute(ColumnsSpanned)?.Remove();
            first.Attribute(TableNs + "number-rows-spanned")?.Remove();
        }
        first.AddBeforeSelf(new XElement(CellName));
        return true;
    }

    /// <summary>Larghezza della colonna (in pixel WPF), o null se non è indicata.</summary>
    internal double? ColumnWidth(int col) =>
        ColumnElement(col, split: false) is { } column
            ? Printing.Units.ParseLength((string?)FindStyle((string?)column.Attribute(StyleName), "table-column")
                ?.Element(StyleNs + "table-column-properties")?.Attribute(StyleNs + "column-width"))
            : null;

    /// <summary>Cambia la larghezza di una sola colonna (con un nuovo stile di colonna, le altre restano com'erano).</summary>
    internal void SetColumnWidth(int col, double width)
    {
        var column = ColumnElement(col, split: true) ?? throw new InvalidOperationException("Colonna non trovata.");
        var source = FindStyle((string?)column.Attribute(StyleName), "table-column");
        var style = source != null
            ? new XElement(source)
            : new XElement(StyleNs + "style", new XAttribute(StyleNs + "family", "table-column"));
        var styles = AutomaticStyles;
        int n = 1;
        while (styles.Elements(StyleNs + "style").Any(s => (string?)s.Attribute(StyleNs + "name") == $"coCinnati{n}")) n++;
        style.SetAttributeValue(StyleNs + "name", $"coCinnati{n}");
        var props = style.Element(StyleNs + "table-column-properties");
        if (props == null) style.AddFirst(props = new XElement(StyleNs + "table-column-properties"));
        props.SetAttributeValue(StyleNs + "column-width", (width * 2.54 / 96).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "cm");
        styles.Add(style);
        column.SetAttributeValue(StyleName, $"coCinnati{n}");
    }

    XElement? FindStyle(string? name, string family) => name == null ? null :
        AutomaticStyles.Elements(StyleNs + "style")
            .FirstOrDefault(s => (string?)s.Attribute(StyleNs + "name") == name && (string?)s.Attribute(StyleNs + "family") == family);

    /// <summary>Elemento table:table-column della colonna; con <paramref name="split"/> separato dalle colonne ripetute insieme a lei.</summary>
    XElement? ColumnElement(int col, bool split)
    {
        int index = 0;
        foreach (var column in Table.Descendants(TableNs + "table-column").ToList())
        {
            int repeat = Repeat(column, ColumnsRepeated);
            if (col >= index + repeat)
            {
                index += repeat;
                continue;
            }
            if (!split || repeat == 1) return column;
            int before = col - index, after = repeat - before - 1;
            column.Attribute(ColumnsRepeated)?.Remove();
            if (before > 0)
            {
                var head = new XElement(column);
                if (before > 1) head.SetAttributeValue(ColumnsRepeated, before);
                column.AddBeforeSelf(head);
            }
            if (after > 0)
            {
                var tail = new XElement(column);
                if (after > 1) tail.SetAttributeValue(ColumnsRepeated, after);
                column.AddAfterSelf(tail);
            }
            return column;
        }
        return null;
    }

    public void SetCellStyle(XElement row, int col, string styleName) => Cell(row, col).SetAttributeValue(StyleName, styleName);

    /// <summary>Aggiunge uno stile di cella automatico (se non esiste già) e ne restituisce il nome.</summary>
    public string EnsureCellStyle(string name, XElement definition)
    {
        var styles = AutomaticStyles;
        if (!styles.Elements(StyleNs + "style").Any(s => (string?)s.Attribute(StyleNs + "name") == name))
        {
            var style = new XElement(definition);
            style.SetAttributeValue(StyleNs + "name", name);
            styles.Add(style);
        }
        return name;
    }

    public XElement InsertBlankRowAfter(XElement anchor)
    {
        var row = new XElement(RowName, new XElement(CellName, new XAttribute(ColumnsRepeated, MaxColumns)));
        var style = anchor.Attribute(StyleName);
        if (style != null) row.SetAttributeValue(StyleName, style.Value);
        anchor.AddAfterSelf(row);
        ExpandCells(row);
        return row;
    }

    /// <param name="parts">Altre parti del file da sostituire o aggiungere (percorso → contenuto; null = da togliere).</param>
    public void Save(IReadOnlyDictionary<string, byte[]?>? parts = null)
    {
        // Si lavora su una copia temporanea e la si sostituisce solo a fine scrittura,
        // così un errore a metà non corrompe il file sincronizzato su Drive.
        var temp = Path.Combine(Path.GetTempPath(), $"cinnati_{Guid.NewGuid():N}.ods");
        File.Copy(FilePath, temp, overwrite: true);
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Update))
            {
                zip.GetEntry("content.xml")?.Delete();
                var entry = zip.CreateEntry("content.xml", CompressionLevel.Optimal);
                using (var stream = entry.Open())
                using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
                    _content.Save(writer);

                foreach (var (name, data) in parts ?? new Dictionary<string, byte[]?>())
                {
                    zip.GetEntry(name)?.Delete();
                    if (data == null) continue;
                    using var part = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                    part.Write(data);
                }
            }
            File.Copy(temp, FilePath, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    // --- dettagli interni -------------------------------------------------------------

    static bool IsCell(XElement e) => e.Name == CellName || e.Name == CoveredCellName;

    static List<XElement> Cells(XElement row) => row.Elements().Where(IsCell).ToList();

    static int Repeat(XElement e, XName attribute) => (int?)e.Attribute(attribute) ?? 1;

    XElement Cell(XElement row, int col)
    {
        var cells = Cells(row);
        while (cells.Count <= col)
        {
            var cell = new XElement(CellName);
            row.Add(cell);
            cells.Add(cell);
        }
        return cells[col];
    }

    /// <summary>
    /// ODS comprime righe/celle uguali con number-*-repeated: le espandiamo nella zona utile
    /// così ogni riga e colonna corrisponde a un elemento XML indirizzabile.
    /// </summary>
    void ExpandRepeats()
    {
        int index = 0, lastContent = 0;
        foreach (var row in Rows)
        {
            int repeat = Repeat(row, RowsRepeated);
            if (row.Descendants(Paragraph).Any()) lastContent = index + repeat;
            index += repeat;
        }

        int limit = lastContent + ExtraRows;
        index = 0;
        foreach (var row in Rows)
        {
            if (index >= limit) break;
            int repeat = Repeat(row, RowsRepeated);
            Split(row, RowsRepeated, limit - index);
            index += repeat;
        }

        foreach (var row in Rows.Take(limit)) ExpandCells(row);
    }

    static void ExpandCells(XElement row)
    {
        int index = 0;
        foreach (var cell in Cells(row))
        {
            if (index >= MaxColumns) break;
            int repeat = Repeat(cell, ColumnsRepeated);
            Split(cell, ColumnsRepeated, MaxColumns - index);
            index += repeat;
        }
    }

    static void Split(XElement element, XName attribute, int singles)
    {
        int repeat = Repeat(element, attribute);
        if (repeat <= 1) return;
        int count = Math.Min(singles, repeat);
        element.Attribute(attribute)?.Remove();
        var last = element;
        for (int i = 1; i < count; i++)
        {
            var copy = new XElement(element);
            last.AddAfterSelf(copy);
            last = copy;
        }
        if (repeat > count)
        {
            var rest = new XElement(element);
            rest.SetAttributeValue(attribute, repeat - count);
            last.AddAfterSelf(rest);
        }
    }

    static void ClearCell(XElement cell)
    {
        cell.Elements(Paragraph).Remove();
        foreach (var attribute in ValueAttributes) cell.Attribute(attribute)?.Remove();
    }

    internal static string ReadText(XElement cell) => string.Join("\n", cell.Elements(Paragraph).Select(InlineText));

    static string InlineText(XElement element)
    {
        var sb = new StringBuilder();
        foreach (var node in element.Nodes())
        {
            if (node is XText text) sb.Append(text.Value);
            else if (node is XElement child)
            {
                if (child.Name == TextNs + "s") sb.Append(' ', (int?)child.Attribute(TextNs + "c") ?? 1);
                else if (child.Name == TextNs + "tab") sb.Append('\t');
                else if (child.Name == TextNs + "line-break") sb.Append('\n');
                else sb.Append(InlineText(child));
            }
        }
        return sb.ToString();
    }

    /// <summary>Crea un text:p; gli spazi multipli vanno codificati con text:s per non essere collassati.</summary>
    static XElement BuildParagraph(string line)
    {
        var p = new XElement(Paragraph);
        var run = new StringBuilder();
        int i = 0;
        while (i < line.Length)
        {
            if (line[i] == ' ' && (i == 0 || (i + 1 < line.Length && line[i + 1] == ' ')))
            {
                int start = i;
                while (i < line.Length && line[i] == ' ') i++;
                int spaces = i - start;
                if (start > 0) { run.Append(' '); spaces--; }
                if (run.Length > 0) { p.Add(new XText(run.ToString())); run.Clear(); }
                if (spaces > 0) p.Add(new XElement(TextNs + "s", spaces > 1 ? new XAttribute(TextNs + "c", spaces) : null));
                continue;
            }
            run.Append(line[i++]);
        }
        if (run.Length > 0) p.Add(new XText(run.ToString()));
        return p;
    }
}
