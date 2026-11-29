using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using CinnatiWorkout.Printing;
using CinnatiWorkout.Workout;
using Xunit;

namespace CinnatiWorkout.Tests;

/// <summary>Jump set: esercizi consecutivi uniti da una parentesi graffa, nell'editor, nella stampa e nel file salvato.</summary>
[Collection(LogoCollection.Name)]
public sealed class JumpSetTests : IDisposable
{
    static readonly string TemplatePath = Path.Combine(AppContext.BaseDirectory, "Data", "scheda-allenamento.ods");
    static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    readonly string _path = Path.Combine(Path.GetTempPath(), $"cinnati_jump_{Guid.NewGuid():N}.ods");

    public JumpSetTests()
    {
        File.Copy(TemplatePath, _path);
        WorkoutPrintLayout.LogoSource = null;
    }

    public void Dispose() => File.Delete(_path);

    /// <summary>Scheda con esercizi chiamati A, B, C, … (tanti quanti <paramref name="count"/>).</summary>
    static WorkoutBlock Block(int count)
    {
        var block = new WorkoutBlock { Headers = ["ESERCIZIO", "REC"] };
        for (int i = 0; i < count; i++) block.InsertRow(i)[0] = ((char)('A' + i)).ToString();
        return block;
    }

    static string Names(WorkoutBlock block) => string.Concat(block.Rows.Select(r => r[0]));

    static List<(int, int)> Sets(WorkoutBlock block) => block.JumpSets().ToList();

    [Fact]
    public void Join_ExtendsExistingJumpSet_AndSplitDividesIt()
    {
        var block = Block(5);
        block.JoinWithNext(1);
        block.JoinWithNext(2);
        Assert.Equal([(1, 3)], Sets(block));

        block.JoinWithNext(0);
        Assert.Equal([(0, 3)], Sets(block));

        // Separare a metà lascia due jump set; un esercizio rimasto da solo esce dal jump set.
        block.SplitAfter(1);
        Assert.Equal([(0, 1), (2, 3)], Sets(block));
        block.SplitAfter(2);
        Assert.Equal([(0, 1)], Sets(block));
        Assert.Equal(0, block.Rows[2].JumpSet);
    }

    [Fact]
    public void AdjacentJumpSets_StaySeparate()
    {
        var block = Block(4);
        block.JoinWithNext(0);
        block.JoinWithNext(2);
        Assert.Equal([(0, 1), (2, 3)], Sets(block));
        Assert.False(block.IsJoinedWithNext(1));

        block.Ungroup(3);
        Assert.Equal([(0, 1)], Sets(block));
    }

    [Fact]
    public void InsertRow_InsideJumpSet_JoinsIt_AndDeleteLeavingOne_Dissolves()
    {
        var block = Block(3);
        block.JoinWithNext(0);
        block.InsertRow(1)[0] = "X";
        Assert.Equal("AXBC", Names(block));
        Assert.Equal([(0, 2)], Sets(block));

        // Aggiunto subito dopo l'ultimo esercizio del jump set, ne resta fuori.
        block.InsertRow(3);
        Assert.Equal([(0, 2)], Sets(block));

        block.Rows.RemoveAt(0);
        block.Rows.RemoveAt(0);
        Assert.Empty(Sets(block));
    }

    [Fact]
    public void MoveRow_ReordersInsideJumpSet_AndMovesWholeJumpSetAtItsEdges()
    {
        var block = Block(5);
        block.JoinWithNext(1);
        block.JoinWithNext(2); // A [B C D] E

        Assert.Equal(1, block.MoveRow(2, -1)); // dentro il jump set
        Assert.Equal("ACBDE", Names(block));
        Assert.Equal([(1, 3)], Sets(block));

        Assert.Equal(0, block.MoveRow(1, -1)); // primo del jump set: sale tutto il jump set
        Assert.Equal("CBDAE", Names(block));
        Assert.Equal([(0, 2)], Sets(block));

        Assert.Equal(4, block.MoveRow(3, +1)); // A scende ed E sale
        Assert.Equal(-1, block.MoveRow(0, -1)); // già in cima
        Assert.Equal("CBDEA", Names(block));

        // Un esercizio scavalca per intero il jump set vicino.
        Assert.Equal(0, block.MoveRow(3, -1));
        Assert.Equal("ECBDA", Names(block));
        Assert.Equal([(1, 3)], Sets(block));
    }

    [Fact]
    public void MoveRow_SwapsTwoNeighbouringJumpSets()
    {
        var block = Block(5);
        block.JoinWithNext(0);
        block.JoinWithNext(2);
        block.JoinWithNext(3); // [A B] [C D E]

        // Dall'ultimo esercizio del jump set (B) scende tutto il jump set, oltre l'intero jump set sotto.
        Assert.Equal(4, block.MoveRow(1, +1));
        Assert.Equal("CDEAB", Names(block));
        Assert.Equal([(0, 2), (3, 4)], Sets(block));
    }

    [Fact]
    public void JumpSets_AreSavedInTheFile_AndPrinted()
    {
        var plan = WorkoutPlan.Load(_path);
        var block = plan.Blocks[0];
        Assert.True(block.Rows.Count >= 5);
        Assert.Empty(Sets(block));
        block.JoinWithNext(1);
        block.JoinWithNext(2);
        block.JoinWithNext(4);
        plan.Save();

        // Riaperto: stessi jump set; salvare di nuovo non li duplica.
        var reopened = WorkoutPlan.Load(_path);
        Assert.Equal([(1, 3), (4, 5)], Sets(reopened.Blocks[0]));
        reopened.Save();
        Assert.Equal([(1, 3), (4, 5)], Sets(WorkoutPlan.Load(_path).Blocks[0]));

        // Nel file: una forma per jump set, con il percorso della parentesi e la stessa posizione della stampa dall'app.
        var shapes = Content(_path).Descendants(Draw + "path").Where(p => (string?)p.Attribute(Draw + "name") == JumpSetBrace.ShapeName).ToList();
        Assert.Equal(2, shapes.Count);
        Assert.All(shapes, s => Assert.StartsWith("M ", (string?)s.Attribute(Svg + "d")));

        var sheet = WorkoutPlan.ReadForPrint(_path);
        WorkoutPrintLayout.Prepare(sheet, WorkoutPrintLayout.AppliedStretch(_path));
        Assert.Equal(2, sheet.JumpSets.Count);
        var squat = sheet.Cells.First(c => c.Value.Text.StartsWith("SQUAT")).Key;
        var first = sheet.JumpSets.OrderBy(j => j.Row1).First();
        // Nella colonna a sinistra della tabella, fuori dai bordi della colonna ESERCIZIO.
        Assert.Equal(squat.Col - 1, first.Col1);
        Assert.Equal(3, first.Row2 - first.Row1 + 1);

        var bounds = JumpSetBrace.Bounds(sheet, first);
        Assert.True(bounds.Right < sheet.ColumnX(squat.Col));
        Assert.True(bounds.Left > sheet.ColumnX(first.Col1));
        var top = shapes.Select(s => Units.ParseLength((string?)s.Attribute(Svg + "y"))!.Value).Min();
        Assert.Equal(bounds.Y, top, 0.5);
        Assert.True(bounds.Bottom <= sheet.RowY(first.Row2 + 1));

        // Si disegna senza errori.
        var page = SheetRenderer.Paginate(sheet)[0];
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen()) SheetRenderer.DrawPage(dc, page);
    }

    [Fact]
    public void Tables_StartFromColumnB_LeavingRoomForBraces_WithSameSheetWidth()
    {
        var original = WorkoutPlan.ReadForPrint(TemplatePath);
        WorkoutPlan.Load(_path).Save();
        // Riaprendo il file già spostato non si sposta di nuovo.
        WorkoutPlan.Load(_path).Save();

        var sheet = WorkoutPlan.ReadForPrint(_path);
        var label = sheet.Cells.First(c => c.Value.Text.StartsWith("SCHEDA A")).Key;
        var header = sheet.Cells.First(c => c.Value.Text == "ESERCIZIO").Key;
        Assert.Equal(1, label.Col);
        Assert.Equal(1, header.Col);
        Assert.Null(sheet.GetCell(header.Row, 0)?.Format.Left);
        // Colonna A stretta, larghezza di A+B (logo) e del foglio invariate.
        Assert.Equal(Units.FromCm(0.6), sheet.ColumnWidth(0), 0.5);
        Assert.Equal(original.ColumnX(2), sheet.ColumnX(2), 0.5);
        Assert.Equal(original.ColumnX(12), sheet.ColumnX(12), 0.5);
    }

    [Fact]
    public void Ungrouping_RemovesTheBraceFromTheFile()
    {
        var plan = WorkoutPlan.Load(_path);
        plan.Blocks[0].JoinWithNext(0);
        plan.Save();

        var reopened = WorkoutPlan.Load(_path);
        reopened.Blocks[0].Ungroup(0);
        reopened.Save();

        Assert.Empty(Sets(WorkoutPlan.Load(_path).Blocks[0]));
        Assert.DoesNotContain(Content(_path).Descendants(Draw + "path"), p => (string?)p.Attribute(Draw + "name") == JumpSetBrace.ShapeName);
        Assert.Empty(WorkoutPlan.ReadForPrint(_path).JumpSets);
    }

    [Fact]
    public void AddedRowsCopyingTheTemplate_DoNotCarryItsBrace()
    {
        var plan = WorkoutPlan.Load(_path);
        plan.Blocks[0].JoinWithNext(0);
        plan.Save(); // la riga modello per le righe nuove ora contiene la parentesi

        var block = plan.Blocks[0];
        block.InsertRow(block.Rows.Count)[0] = "NUOVO";
        plan.AddBlock();
        plan.Save();

        var reopened = WorkoutPlan.Load(_path);
        Assert.Equal([(0, 1)], Sets(reopened.Blocks[0]));
        Assert.All(reopened.Blocks.Skip(1), b => Assert.Empty(Sets(b)));
    }

    static XDocument Content(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var stream = zip.GetEntry("content.xml")!.Open();
        return XDocument.Load(stream);
    }
}
