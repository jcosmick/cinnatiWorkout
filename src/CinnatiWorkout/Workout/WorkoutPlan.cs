using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Data;
using System.Xml.Linq;
using CinnatiWorkout.Ods;

namespace CinnatiWorkout.Workout;

/// <summary>Una riga esercizio: un valore per ogni colonna d'intestazione della scheda.</summary>
public sealed class ExerciseRow : Observable
{
    readonly string[] _values;

    internal XElement? Element { get; set; }
    internal Action? Changed { get; set; }

    public ExerciseRow(int columns) => _values = Enumerable.Repeat("", columns).ToArray();

    [IndexerName("Item")]
    public string this[int index]
    {
        get => _values[index];
        set
        {
            value ??= "";
            if (_values[index] == value) return;
            _values[index] = value;
            Raise(Binding.IndexerName);
            Changed?.Invoke();
        }
    }

    public int Count => _values.Length;

    int _jumpSet;

    /// <summary>
    /// Jump set dell'esercizio (0 = nessuno): gli esercizi consecutivi con lo stesso numero si eseguono di seguito e sono
    /// uniti da una parentesi graffa. Si cambia con i metodi di <see cref="WorkoutBlock"/>, che lo tengono coerente.
    /// </summary>
    public int JumpSet
    {
        get => _jumpSet;
        internal set { if (Set(ref _jumpSet, value)) Changed?.Invoke(); }
    }

    internal void Load(int index, string value) => _values[index] = value ?? "";
}

/// <summary>Un blocco "SCHEDA X:" con intestazione, righe esercizio e nota sotto la tabella.</summary>
public sealed class WorkoutBlock : Observable
{
    /// <summary>
    /// Caratteri massimi della nota di scheda: con due schede da 9 esercizi, entrambe con una nota così lunga (anche
    /// tutta in maiuscolo), le due schede stanno ancora sullo stesso foglio senza rimpicciolire la stampa.
    /// Misurato: fino a circa 1090 caratteri in maiuscolo e 1390 in minuscolo; si tiene un margine per il diverso
    /// andare a capo delle parole (vedi WorkoutBlockNoteTests).
    /// </summary>
    public const int NoteMaxLength = 1000;

    string _name = "", _note = "";

    public string Name
    {
        get => _name;
        set { if (Set(ref _name, value)) Changed?.Invoke(); }
    }

    /// <summary>Nota della scheda, sotto la tabella degli esercizi (riga unita su tutta la larghezza della tabella).</summary>
    public string Note
    {
        get => _note;
        set { if (Set(ref _note, value ?? "")) Changed?.Invoke(); }
    }

    public required IReadOnlyList<string> Headers { get; init; }
    internal IReadOnlyList<int> Columns { get; init; } = [];
    /// <summary>Colonne occupate dalla tabella, dalla prima colonna alla fine dell'ultima (per unire la riga della nota).</summary>
    internal int Span { get; init; } = 1;
    internal int LabelColumn { get; init; }
    internal XElement? LabelRow { get; set; }
    internal XElement? HeaderRow { get; set; }
    internal XElement? NoteRow { get; set; }
    internal List<XElement> SavedRowElements { get; } = [];
    internal Action? Changed { get; set; }

    public ObservableCollection<ExerciseRow> Rows { get; } = [];

    // --- jump set --------------------------------------------------------------------------
    // Un jump set è una sequenza di almeno due esercizi consecutivi con lo stesso ExerciseRow.JumpSet. Dopo ogni modifica
    // i numeri si riassegnano (1, 2, … dall'alto) e un esercizio rimasto da solo esce dal jump set.

    bool _moving;

    /// <summary>Uno o più jump set sono cambiati (uniti, separati, spostati o con esercizi tolti).</summary>
    public event EventHandler? JumpSetsChanged;

    public WorkoutBlock() => Rows.CollectionChanged += (_, _) => { if (!_moving) NormalizeJumpSets(); };

    /// <summary>true se l'esercizio alla posizione <paramref name="index"/> e il successivo sono nello stesso jump set.</summary>
    public bool IsJoinedWithNext(int index) =>
        index >= 0 && index + 1 < Rows.Count && Rows[index].JumpSet != 0 && Rows[index].JumpSet == Rows[index + 1].JumpSet;

    /// <summary>Primo e ultimo esercizio del jump set che contiene <paramref name="index"/> (l'esercizio stesso se non è in un jump set).</summary>
    public (int First, int Last) JumpSetAt(int index)
    {
        int first = index, last = index;
        while (IsJoinedWithNext(first - 1)) first--;
        while (IsJoinedWithNext(last)) last++;
        return (first, last);
    }

    /// <summary>Jump set della scheda, dall'alto: primo e ultimo esercizio di ciascuno.</summary>
    public IEnumerable<(int First, int Last)> JumpSets()
    {
        for (int i = 0; i < Rows.Count; i++)
        {
            var range = JumpSetAt(i);
            if (range.Last > range.First) yield return range;
            i = range.Last;
        }
    }

    /// <summary>Unisce l'esercizio <paramref name="index"/> al successivo (con i rispettivi jump set, se ne hanno già uno).</summary>
    public void JoinWithNext(int index)
    {
        if (index < 0 || index + 1 >= Rows.Count || IsJoinedWithNext(index)) return;
        var (first, _) = JumpSetAt(index);
        var (_, last) = JumpSetAt(index + 1);
        int id = Rows.Max(r => r.JumpSet) + 1;
        for (int i = first; i <= last; i++) Rows[i].JumpSet = id;
        NormalizeJumpSets();
    }

    /// <summary>Divide il jump set tra l'esercizio <paramref name="index"/> e il successivo.</summary>
    public void SplitAfter(int index)
    {
        if (!IsJoinedWithNext(index)) return;
        var (_, last) = JumpSetAt(index);
        int id = Rows.Max(r => r.JumpSet) + 1;
        for (int i = index + 1; i <= last; i++) Rows[i].JumpSet = id;
        NormalizeJumpSets();
    }

    /// <summary>Scioglie il jump set che contiene l'esercizio <paramref name="index"/>.</summary>
    public void Ungroup(int index)
    {
        if (index < 0 || index >= Rows.Count) return;
        var (first, last) = JumpSetAt(index);
        for (int i = first; i <= last; i++) Rows[i].JumpSet = 0;
        NormalizeJumpSets();
    }

    /// <summary>Esercizio vuoto alla posizione indicata: se cade dentro un jump set, ne fa parte.</summary>
    public ExerciseRow InsertRow(int index)
    {
        var row = new ExerciseRow(Headers.Count);
        if (IsJoinedWithNext(index - 1)) row.JumpSet = Rows[index - 1].JumpSet;
        Rows.Insert(index, row);
        return row;
    }

    /// <summary>
    /// Incolla gli esercizi copiati alla posizione indicata. Incollati dentro un jump set, ne fanno parte tutti;
    /// altrimenti i jump set copiati restano tali tra gli esercizi incollati.
    /// </summary>
    public List<ExerciseRow> PasteRows(int index, CopiedExercises copied)
    {
        index = Math.Clamp(index, 0, Rows.Count);
        int inside = IsJoinedWithNext(index - 1) ? Rows[index - 1].JumpSet : 0;
        int fresh = Rows.Select(r => r.JumpSet).DefaultIfEmpty(0).Max() + 1;
        var values = copied.ValuesFor(Headers);
        var pasted = new List<ExerciseRow>();
        _moving = true;
        try
        {
            for (int k = 0; k < values.Count; k++)
            {
                var row = new ExerciseRow(Headers.Count);
                for (int i = 0; i < Headers.Count; i++) row.Load(i, values[k][i]);
                int source = copied.Rows[k].JumpSet;
                row.JumpSet = inside != 0 ? inside : source != 0 ? fresh + source : 0;
                Rows.Insert(index + k, row);
                pasted.Add(row);
            }
        }
        finally
        {
            _moving = false;
        }
        NormalizeJumpSets();
        return pasted;
    }

    /// <summary>
    /// Sposta l'esercizio di un posto (<paramref name="delta"/> = -1 su, +1 giù) senza mai spezzare un jump set: dentro il
    /// suo jump set cambia ordine con il vicino; dal primo o dall'ultimo posto sposta tutto il jump set. Un esercizio o un
    /// jump set scavalca per intero il jump set vicino. Restituisce la nuova posizione dell'esercizio (-1 se non si muove).
    /// </summary>
    public int MoveRow(int index, int delta)
    {
        int target = index + delta;
        if (index < 0 || index >= Rows.Count || target < 0 || target >= Rows.Count || delta is not (1 or -1)) return -1;
        var (first, last) = JumpSetAt(index);
        if (target >= first && target <= last)
        {
            Rows.Move(index, target);
            return target;
        }

        // Si sposta il gruppo [first, last] oltre il vicino (esercizio o jump set intero) portando il vicino dall'altra parte.
        var (neighborFirst, neighborLast) = JumpSetAt(delta < 0 ? first - 1 : last + 1);
        int neighborCount = neighborLast - neighborFirst + 1;
        _moving = true;
        try
        {
            for (int k = 0; k < neighborCount; k++)
            {
                if (delta < 0) Rows.Move(neighborFirst, last);
                else Rows.Move(neighborFirst + k, first + k);
            }
        }
        finally
        {
            _moving = false;
        }
        NormalizeJumpSets();
        return index + delta * neighborCount;
    }

    void NormalizeJumpSets()
    {
        int next = 1;
        for (int i = 0; i < Rows.Count;)
        {
            int last = i;
            if (Rows[i].JumpSet != 0)
                while (last + 1 < Rows.Count && Rows[last + 1].JumpSet == Rows[i].JumpSet) last++;
            int id = last > i ? next++ : 0;
            for (int k = i; k <= last; k++) Rows[k].JumpSet = id;
            i = last + 1;
        }
        JumpSetsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Al caricamento: unisce in un jump set gli esercizi da <paramref name="first"/> a <paramref name="last"/>.</summary>
    internal void LoadJumpSet(int first, int last)
    {
        int id = Rows.Max(r => r.JumpSet) + 1;
        for (int i = first; i <= last && i < Rows.Count; i++) Rows[i].JumpSet = id;
        NormalizeJumpSets();
    }
}

public sealed class WorkoutPlan : Observable
{
    static readonly Regex BlockLabel = new(@"^\s*SCHEDA\b", RegexOptions.IgnoreCase);
    static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";

    readonly OdsDocument _doc;
    readonly List<WorkoutBlock> _removed = [];
    XElement? _titleRow, _noteRow;
    XElement? _templateLabel, _templateHeader, _templateRow;
    string _title = "", _note = "";
    bool _isDirty;

    public string FilePath => _doc.FilePath;
    public ObservableCollection<WorkoutBlock> Blocks { get; } = [];
    public bool CanAddBlock => _templateHeader != null;

    /// <summary>Intestazione grande sopra le schede (es. "GIADA OTTOBRE-NOVEMBRE 2026"); non mostrata nell'editor.</summary>
    public string Title
    {
        get => _title;
        set { if (Set(ref _title, value ?? "")) MarkDirty(); }
    }

    /// <summary>Nota generale della scheda (riga evidenziata tra intestazione e prima scheda).</summary>
    public string Note
    {
        get => _note;
        set { if (Set(ref _note, value ?? "")) MarkDirty(); }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set { if (Set(ref _isDirty, value)) DirtyChanged?.Invoke(this, EventArgs.Empty); }
    }

    public event EventHandler? DirtyChanged;

    WorkoutPlan(OdsDocument doc) => _doc = doc;

    public static WorkoutPlan Load(string path)
    {
        var plan = new WorkoutPlan(OdsDocument.Load(path));
        plan.Parse();
        return plan;
    }

    public WorkoutBlock AddBlock()
    {
        var model = Blocks.FirstOrDefault() ?? throw new InvalidOperationException("Nessuna scheda da usare come modello.");
        var letter = (char)('A' + Blocks.Count);
        var block = new WorkoutBlock
        {
            Name = $"SCHEDA {letter}:",
            Headers = model.Headers,
            Columns = model.Columns,
            Span = model.Span,
            LabelColumn = model.LabelColumn,
        };
        for (int i = 0; i < 6; i++) block.Rows.Add(new ExerciseRow(block.Headers.Count));
        Track(block);
        Blocks.Add(block);
        MarkDirty();
        return block;
    }

    public void RemoveBlock(WorkoutBlock block)
    {
        if (!Blocks.Remove(block)) return;
        if (block.LabelRow != null) _removed.Add(block);
        MarkDirty();
    }

    /// <summary>Svuota tutti i valori mantenendo struttura e numero di righe (per un nuovo file).</summary>
    public void ClearAll()
    {
        Note = "";
        foreach (var block in Blocks)
        {
            block.Note = "";
            foreach (var row in block.Rows)
                for (int i = 0; i < row.Count; i++) row[i] = "";
            foreach (var (first, _) in block.JumpSets().ToList()) block.Ungroup(first);
        }
    }

    public void Save()
    {
        foreach (var block in _removed) RemoveFromSheet(block);
        _removed.Clear();

        if (_titleRow != null) _doc.SetText(_titleRow, 0, Title);
        SaveNote();

        XElement? previousEnd = null;
        foreach (var block in Blocks)
        {
            if (block.LabelRow == null || block.HeaderRow == null) InsertBlockRows(block, previousEnd);
            _doc.SetText(block.LabelRow!, block.LabelColumn, block.Name);

            foreach (var element in block.SavedRowElements.Except(block.Rows.Select(r => r.Element)).ToList())
                element!.Remove();

            var last = block.HeaderRow!;
            foreach (var row in block.Rows)
            {
                if (row.Element == null)
                {
                    row.Element = _doc.CloneRowAfter(last, _templateRow ?? block.HeaderRow!, clearText: true);
                }
                else if (last.ElementsAfterSelf().FirstOrDefault() != row.Element)
                {
                    row.Element.Remove();
                    last.AddAfterSelf(row.Element);
                }
                for (int i = 0; i < block.Columns.Count; i++) _doc.SetText(row.Element, block.Columns[i], row[i]);
                last = row.Element;
            }

            block.SavedRowElements.Clear();
            block.SavedRowElements.AddRange(block.Rows.Select(r => r.Element!));
            previousEnd = SaveBlockNote(block, last);
        }
        SaveJumpSets();

        // Il file salvato (quello che Drive sincronizza) prende lo stesso layout della stampa dall'app.
        var parts = WorkoutPrintLayout.Apply(_doc, WorkoutPrintLayout.LogoSource?.Invoke());
        _doc.Save(parts);
        RefreshTemplates();
        IsDirty = false;
    }

    /// <summary>
    /// Parentesi dei jump set: una forma nella cella a sinistra del primo esercizio, che arriva fino a quella dell'ultimo
    /// (table:end-cell-address). Si riscrivono tutte; posizione, misura e forma le calcola <see cref="WorkoutPrintLayout"/>
    /// sulle righe definitive. Prima si tolgono anche quelle copiate nelle righe nuove dalla riga modello.
    /// </summary>
    void SaveJumpSets()
    {
        foreach (var old in _doc.TableElement.Descendants(Draw + "path").Where(Printing.OdsSheetReader.IsJumpSet).ToList()) old.Remove();

        var index = new Dictionary<XElement, int>();
        int r = 0;
        foreach (var row in _doc.Rows)
        {
            index[row] = r;
            r += (int?)row.Attribute(OdsDocument.TableNs + "number-rows-repeated") ?? 1;
        }
        var sheetName = "'" + ((string?)_doc.TableElement.Attribute(OdsDocument.TableNs + "name") ?? "Foglio1").Replace("'", "''") + "'";

        foreach (var block in Blocks)
        {
            // Nella colonna a sinistra della tabella (vedi MakeRoomForJumpSets); senza, la parentesi non avrebbe posto.
            int column = block.Columns[0] - 1;
            if (column < 0) continue;
            foreach (var (first, last) in block.JumpSets())
            {
                var end = $"{sheetName}.{ColumnLetters(column)}{index[block.Rows[last].Element!] + 1}";
                _doc.CellElement(block.Rows[first].Element!, column).AddFirst(new XElement(Draw + "path",
                    new XAttribute(Draw + "name", Printing.JumpSetBrace.ShapeName),
                    new XAttribute(OdsDocument.TableNs + "end-cell-address", end)));
            }
        }
    }

    static string ColumnLetters(int col)
    {
        var letters = "";
        for (int c = col + 1; c > 0; c = (c - 1) / 26) letters = (char)('A' + (c - 1) % 26) + letters;
        return letters;
    }

    /// <summary>
    /// Le schede aggiunte dopo un salvataggio copiano le righe com'erano nel file appena scritto
    /// (testi già ingranditi), non come erano all'apertura.
    /// </summary>
    void RefreshTemplates()
    {
        var model = Blocks.FirstOrDefault(b => b.LabelRow != null && b.HeaderRow != null);
        if (model == null) return;
        _templateLabel = new XElement(model.LabelRow!);
        _templateHeader = new XElement(model.HeaderRow!);
        if (model.SavedRowElements.Count > 0) _templateRow = new XElement(model.SavedRowElements[0]);
    }

    void InsertBlockRows(WorkoutBlock block, XElement? previousEnd)
    {
        var anchor = previousEnd ?? _noteRow ?? _titleRow ?? _doc.Rows.First();
        anchor = _doc.InsertBlankRowAfter(anchor);
        anchor = _doc.InsertBlankRowAfter(anchor);
        block.LabelRow = _doc.CloneRowAfter(anchor, _templateLabel!, clearText: true);
        block.HeaderRow = _doc.CloneRowAfter(block.LabelRow, _templateHeader!, clearText: false);
    }

    /// <summary>
    /// Scrive la nota generale. Se il file non ha ancora la riga della nota, la crea sotto
    /// l'intestazione con lo stesso aspetto della stampa (riga unita su tutte le colonne, testo a sinistra, senza sfondo).
    /// </summary>
    void SaveNote()
    {
        if (_noteRow != null)
        {
            _doc.SetText(_noteRow, 0, Note);
            return;
        }
        if (Note.Trim().Length == 0) return;

        // Intestazione, una riga vuota, la nota, poi lo spazio prima della prima scheda.
        var anchor = _titleRow ?? Blocks.FirstOrDefault()?.LabelRow?.ElementsBeforeSelf().LastOrDefault() ?? _doc.Rows.First();
        if (_titleRow != null && anchor.ElementsAfterSelf().FirstOrDefault() is { } spacer && _doc.IsEmpty(spacer)
            && spacer != Blocks.FirstOrDefault()?.LabelRow)
            anchor = spacer;
        else
            anchor = _doc.InsertBlankRowAfter(anchor);
        _noteRow = _doc.InsertBlankRowAfter(anchor);

        int span = _titleRow != null ? Math.Max(_doc.ColumnSpan(_titleRow, 0), 1) : 12;
        if (span == 1) span = 12;
        _doc.SetCellStyle(_noteRow, 0, _doc.EnsureCellStyle(WorkoutPrintLayout.NoteStyleName, NoteStyle()));
        _doc.MergeAcross(_noteRow, 0, span);
        _doc.SetText(_noteRow, 0, Note);
    }

    /// <summary>
    /// Scrive la nota della scheda nella riga subito sotto l'ultimo esercizio (creata se manca, tolta se la nota è vuota),
    /// con lo stesso aspetto della nota generale. Restituisce l'ultima riga della scheda.
    /// </summary>
    XElement SaveBlockNote(WorkoutBlock block, XElement last)
    {
        if (block.Note.Trim().Length == 0)
        {
            block.NoteRow?.Remove();
            block.NoteRow = null;
            return last;
        }

        int column = block.Columns[0];
        if (block.NoteRow == null)
        {
            // Riga nuova senza lo stile (l'altezza) delle righe esercizio: l'altezza la decide il testo.
            block.NoteRow = _doc.InsertBlankRowAfter(last);
            block.NoteRow.Attribute(OdsDocument.TableNs + "style-name")?.Remove();
            _doc.SetCellStyle(block.NoteRow, column, BlockNoteStyle());
            _doc.MergeAcross(block.NoteRow, column, Math.Max(block.Span, 1));
        }
        else if (last.ElementsAfterSelf().FirstOrDefault() != block.NoteRow)
        {
            block.NoteRow.Remove();
            last.AddAfterSelf(block.NoteRow);
        }
        _doc.SetText(block.NoteRow, column, block.Note);
        return block.NoteRow;
    }

    /// <summary>Stile delle note: senza sfondo, a sinistra, a capo; la nota generale in grassetto, quelle di scheda no.</summary>
    static XElement NoteStyle(bool bold = true)
    {
        XNamespace style = OdsDocument.StyleNs, fo = OdsDocument.FoNs;
        return new XElement(style + "style",
            new XAttribute(style + "family", "table-cell"),
            new XAttribute(style + "parent-style-name", "Default"),
            new XElement(style + "table-cell-properties",
                new XAttribute(fo + "wrap-option", "wrap"),
                new XAttribute(style + "text-align-source", "fix"),
                new XAttribute(style + "vertical-align", "middle")),
            new XElement(style + "paragraph-properties",
                new XAttribute(fo + "text-align", "start")),
            new XElement(style + "text-properties",
                new XAttribute(fo + "color", "#000000"),
                new XAttribute(style + "font-name", "Arial"),
                new XAttribute(fo + "font-size", "11pt"),
                new XAttribute(fo + "font-weight", bold ? "bold" : "normal")));
    }

    string BlockNoteStyle() => _doc.EnsureCellStyle(WorkoutPrintLayout.BlockNoteStyleName, NoteStyle(bold: false));

    void RemoveFromSheet(WorkoutBlock block)
    {
        var last = block.NoteRow ?? block.SavedRowElements.LastOrDefault() ?? block.HeaderRow ?? block.LabelRow!;
        // Toglie anche fino a due righe vuote di separazione successive.
        foreach (var spacer in last.ElementsAfterSelf().Take(2).TakeWhile(_doc.IsEmpty).ToList()) spacer.Remove();
        block.NoteRow?.Remove();
        foreach (var element in block.SavedRowElements) element.Remove();
        block.HeaderRow?.Remove();
        block.LabelRow?.Remove();
    }

    /// <summary>Larghezza della colonna A quando le schede partono dalla colonna B: lo spazio per le parentesi dei jump set.</summary>
    static readonly double JumpSetGutter = Printing.Units.FromCm(0.6);

    /// <summary>
    /// Le parentesi dei jump set stanno fuori dalla tabella, a sinistra: se le schede partono dalla colonna A, si spostano
    /// in B (etichetta "SCHEDA …", intestazione, esercizi e nota di scheda) e la colonna A diventa stretta e vuota.
    /// La colonna B si allarga di quanto si restringe A, così la larghezza del foglio, l'intestazione e il logo non cambiano:
    /// la tabella (e la colonna ESERCIZIO) perde solo lo spazio delle parentesi. Come per la colonna NOTE, il documento in
    /// memoria cambia subito (editor, stampa e file al salvataggio).
    /// </summary>
    void MakeRoomForJumpSets(List<XElement> rows)
    {
        int first = -1;
        for (int i = 0; i + 1 < rows.Count && first < 0; i++)
        {
            var (column, text) = _doc.FirstText(rows[i]);
            if (column == 0 && text != null && BlockLabel.IsMatch(text) && OdsDocument.StartsWithContent(rows[i + 1])) first = i;
        }
        if (first < 0 || _doc.ColumnWidth(0) is not { } a || _doc.ColumnWidth(1) is not { } b || a < JumpSetGutter + Printing.Units.FromCm(1)) return;

        var shifted = rows.Skip(first).Where(OdsDocument.StartsWithContent).ToList();
        if (!shifted.All(r => _doc.ShiftFirstCellRight(r, dryRun: true))) return;
        foreach (var row in shifted) _doc.ShiftFirstCellRight(row, dryRun: false);
        _doc.SetColumnWidth(0, JumpSetGutter);
        _doc.SetColumnWidth(1, b + a - JumpSetGutter);
    }

    void Parse()
    {
        MakeRoomForJumpSets(_doc.Rows);
        var rows = _doc.Rows;
        int firstLabel = -1;

        for (int i = 0; i < rows.Count - 1; i++)
        {
            var (labelColumn, label) = _doc.FirstText(rows[i]);
            if (label == null || !BlockLabel.IsMatch(label)) continue;

            var header = rows[i + 1];
            var columns = new List<int>();
            var headers = new List<string>();
            for (int c = 0; c < OdsDocument.MaxColumns; c++)
            {
                var text = _doc.GetText(header, c).Trim();
                if (text.Length == 0) continue;
                columns.Add(c);
                headers.Add(text);
            }
            if (columns.Count == 0) continue;
            if (firstLabel < 0) firstLabel = i;

            // La colonna NOTE non si usa più: si toglie e il suo spazio va alla colonna a sinistra (ESERCIZIO).
            // Il documento in memoria cambia subito, così sparisce dall'editor, dalla stampa e dal file al salvataggio.
            int noteIndex = headers.FindIndex(IsNoteHeader);
            int headerSpan = _doc.ColumnSpan(header, columns[0]);
            var exerciseRows = BlockRows(rows, i + 2, columns[0], headerSpan);
            if (noteIndex > 0)
            {
                // Il contenuto della colonna NOTE si scarta (anche dove l'unione non è possibile).
                int noteColumn = columns[noteIndex];
                foreach (var row in exerciseRows.Prepend(header))
                    if (!_doc.MergeIntoLeft(row, noteColumn)) _doc.SetText(row, noteColumn, "");
                columns.RemoveAt(noteIndex);
                headers.RemoveAt(noteIndex);
            }

            var block = new WorkoutBlock
            {
                Name = label,
                Headers = headers,
                Columns = columns,
                Span = columns[^1] + _doc.ColumnSpan(header, columns[^1]) - columns[0],
                LabelColumn = labelColumn,
                LabelRow = rows[i],
                HeaderRow = header,
            };

            foreach (var row in exerciseRows)
            {
                var exercise = new ExerciseRow(columns.Count) { Element = row };
                for (int k = 0; k < columns.Count; k++) exercise.Load(k, _doc.GetText(row, columns[k]));
                block.Rows.Add(exercise);
                block.SavedRowElements.Add(row);
            }
            int j = i + 2 + exerciseRows.Count;

            // Jump set: la parentesi è nella cella a sinistra del primo esercizio e arriva fino alla riga dell'ultimo.
            for (int k = 0; k < exerciseRows.Count && columns[0] > 0; k++)
            {
                var brace = _doc.CellElement(exerciseRows[k], columns[0] - 1).Elements(Draw + "path").FirstOrDefault(Printing.OdsSheetReader.IsJumpSet);
                var end = Printing.OdsSheetReader.ParseAddress((string?)brace?.Attribute(OdsDocument.TableNs + "end-cell-address") ?? "");
                if (end == null) continue;
                int last = Math.Min(k + end.Value.Row - (i + 2 + k), exerciseRows.Count - 1);
                if (last > k) block.LoadJumpSet(k, last);
            }

            // Nota della scheda: la riga con testo subito sotto gli esercizi, unita oltre la colonna ESERCIZIO.
            // Lo stile si riporta a quello delle note (senza sfondo, a sinistra), anche per le note scritte a mano nel file.
            if (j < rows.Count && IsBlockNoteRow(rows[j], columns[0], headerSpan))
            {
                block.NoteRow = rows[j];
                block.Note = _doc.GetText(rows[j], columns[0]);
                _doc.SetCellStyle(rows[j], columns[0], BlockNoteStyle());
                j++;
            }

            _templateLabel ??= new XElement(rows[i]);
            _templateHeader ??= new XElement(header);
            if (_templateRow == null && block.SavedRowElements.Count > 0) _templateRow = new XElement(block.SavedRowElements[0]);

            Track(block);
            Blocks.Add(block);
            i = j - 1;
        }

        // Sopra le schede, le righe con testo in colonna A: la prima è l'intestazione
        // (es. "GIADA OTTOBRE-NOVEMBRE 2026"), l'ultima, se diversa, è la nota generale.
        var top = Enumerable.Range(0, Math.Max(firstLabel, 0))
            .Select(i => (Row: rows[i], Text: _doc.FirstText(rows[i])))
            .Where(x => x.Text.Column == 0)
            .ToList();
        if (top.Count > 0)
        {
            _titleRow = top[0].Row;
            _title = top[0].Text.Text!;
        }
        if (top.Count > 1)
        {
            _noteRow = top[^1].Row;
            _note = _doc.GetText(_noteRow, 0);
        }
        if (_titleRow != null) RemoveSpaceAboveTitle();

        Blocks.CollectionChanged += (_, _) => MarkDirty();
    }

    /// <summary>
    /// Il nome dell'atleta sale subito sotto l'intestazione del personal trainer: si tolgono le righe vuote in mezzo
    /// (il logo, a sinistra, può scendere accanto al nome centrato). Come per la colonna NOTE, il documento in memoria
    /// cambia subito, così vale per l'editor, la stampa e il file al salvataggio.
    /// </summary>
    void RemoveSpaceAboveTitle()
    {
        var above = _titleRow!.ElementsBeforeSelf(OdsDocument.TableNs + "table-row").ToList();
        int keep = above.Count;
        while (keep > 0 && _doc.IsEmpty(above[keep - 1])) keep--;
        // Solo tra l'intestazione e il nome: se sopra il nome è tutto vuoto non c'è niente da avvicinare.
        if (keep == 0 || keep == above.Count) return;

        // Non si toccano righe con immagini nelle celle o coperte da un'unione verticale che parte più in alto.
        var empty = above.Skip(keep).ToList();
        if (empty.Any(r => r.Descendants().Any(e => e.Name.LocalName == "frame"))) return;
        int Repeat(XElement row) => (int?)row.Attribute(OdsDocument.TableNs + "number-rows-repeated") ?? 1;
        int kept = above.Take(keep).Sum(Repeat), index = 0;
        foreach (var row in above.Take(keep))
        {
            int span = row.Elements().Select(c => (int?)c.Attribute(OdsDocument.TableNs + "number-rows-spanned") ?? 1).DefaultIfEmpty(1).Max();
            if (index + Repeat(row) - 1 + span - 1 >= kept) return;
            index += Repeat(row);
        }
        foreach (var row in empty) row.Remove();
    }

    /// <summary>Riga della nota di scheda: testo nella prima colonna, in una cella unita più larga della colonna ESERCIZIO.</summary>
    bool IsBlockNoteRow(XElement row, int column, int headerSpan)
    {
        var (_, text) = _doc.FirstText(row);
        return text != null && !BlockLabel.IsMatch(text) && _doc.GetText(row, column).Length > 0
               && _doc.ColumnSpan(row, column) > Math.Max(headerSpan, 1);
    }

    static bool IsNoteHeader(string header) => header.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Righe esercizio di una scheda a partire da <paramref name="first"/>. Anche le righe vuote ma formattate come
    /// esercizi (stessa unione di celle o stesso stile) fanno parte della scheda: sono gli spazi lasciati liberi da compilare.
    /// </summary>
    List<XElement> BlockRows(List<XElement> rows, int first, int column, int headerSpan)
    {
        var result = new List<XElement>();
        string? rowStyle = null;
        for (int j = first; j < rows.Count; j++)
        {
            var row = rows[j];
            var (_, text) = _doc.FirstText(row);
            if (text != null && BlockLabel.IsMatch(text)) break;
            if (IsBlockNoteRow(row, column, headerSpan)) break;
            if (text == null)
            {
                bool sameSpan = headerSpan > 1 && _doc.ColumnSpan(row, column) == headerSpan;
                bool sameStyle = rowStyle != null && _doc.CellStyle(row, column) == rowStyle;
                if (!sameSpan && !sameStyle) break;
            }
            rowStyle ??= _doc.CellStyle(row, column);
            result.Add(row);
        }
        return result;
    }

    /// <summary>
    /// Foglio da stampare con i dati salvati su disco, senza la colonna NOTE anche se il file non è ancora stato
    /// risalvato dall'app.
    /// </summary>
    public static Printing.Sheet ReadForPrint(string path)
    {
        var plan = Load(path);
        return Printing.OdsSheetReader.ReadFirst(plan._doc.Content, plan._doc.ReadPart("styles.xml"));
    }

    void Track(WorkoutBlock block)
    {
        block.Changed = MarkDirty;
        foreach (var row in block.Rows) row.Changed = MarkDirty;
        block.Rows.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null)
                foreach (ExerciseRow row in e.NewItems) row.Changed = MarkDirty;
            MarkDirty();
        };
    }

    void MarkDirty() => IsDirty = true;
}
