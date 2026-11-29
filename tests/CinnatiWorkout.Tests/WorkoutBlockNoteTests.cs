using System.IO;
using CinnatiWorkout.Printing;
using CinnatiWorkout.Workout;
using Xunit;

namespace CinnatiWorkout.Tests;

/// <summary>
/// Note di scheda (sotto la tabella degli esercizi), nome dell'atleta subito sotto l'intestazione e quante note
/// ci stanno con due schede da 9 esercizi sullo stesso foglio senza rimpicciolire la stampa.
/// </summary>
[Collection(LogoCollection.Name)]
public sealed class WorkoutBlockNoteTests : IDisposable
{
    static readonly string TemplatePath = Path.Combine(AppContext.BaseDirectory, "Data", "scheda-allenamento.ods");

    readonly string _path = Path.Combine(Path.GetTempPath(), $"cinnati_note_{Guid.NewGuid():N}.ods");

    public WorkoutBlockNoteTests()
    {
        File.Copy(TemplatePath, _path);
        WorkoutPrintLayout.LogoSource = null;
    }

    public void Dispose() => File.Delete(_path);

    static (int Row, int Col) Find(Sheet sheet, string text) =>
        sheet.Cells.First(c => c.Value.Text.Contains(text, StringComparison.OrdinalIgnoreCase)).Key;

    static Sheet ReadPrepared(string path)
    {
        var sheet = WorkoutPlan.ReadForPrint(path);
        WorkoutPrintLayout.Prepare(sheet, WorkoutPrintLayout.AppliedStretch(path));
        return sheet;
    }

    /// <summary>Scala della stampa del primo foglio e scala con cui la tabella riempie la larghezza utile.</summary>
    static (double Scale, double FullWidth) Scales(Sheet sheet)
    {
        var page = sheet.Page;
        double availW = page.Paper.Width - page.Margins.Left - page.Margins.Right;
        double contentW = sheet.ColumnX(sheet.PrintArea.Col2 + 1) - sheet.ColumnX(sheet.PrintArea.Col1);
        return (SheetRenderer.Paginate(sheet)[0].Scale, availW / contentW);
    }

    /// <summary>Testo realistico di <paramref name="length"/> caratteri (parole e virgole), facoltativamente tutto maiuscolo.</summary>
    static string NoteText(int length, bool upper = false)
    {
        var words = "Eseguire il riscaldamento con attenzione, mantenere la tecnica corretta e recuperare bene tra le serie pesanti".Split(' ');
        var text = "";
        for (int k = 0; text.Length < length; k++) text += (text.Length > 0 ? " " : "") + words[k % words.Length];
        text = text[..length];
        return upper ? text.ToUpperInvariant() : text;
    }

    /// <summary>Tutte le schede con esattamente <paramref name="exercises"/> esercizi compilati e la nota generale su una riga.</summary>
    static void WithExercises(WorkoutPlan plan, int exercises)
    {
        plan.Title = "FRANCESCO ROSSI OTTOBRE-NOVEMBRE 2026";
        plan.Note = "All'inizio sempre: foam roller, mobilità anche, gambe, spalle";
        foreach (var block in plan.Blocks)
        {
            while (block.Rows.Count > exercises) block.Rows.RemoveAt(block.Rows.Count - 1);
            while (block.Rows.Count < exercises)
            {
                var row = new ExerciseRow(block.Headers.Count);
                row[0] = "ESERCIZIO AGGIUNTO";
                row[1] = "2'";
                row[3] = "TEST 8 + 2X6";
                block.Rows.Add(row);
            }
        }
    }

    // --- nota di scheda --------------------------------------------------------------------

    [Fact]
    public void BlockNote_IsSavedUnderTheTable_LeftAlignedWithoutBackground()
    {
        var plan = WorkoutPlan.Load(_path);
        int exercises = plan.Blocks[0].Rows.Count;
        plan.Blocks[0].Note = "Recupero completo tra le serie";
        plan.Save();

        var reloaded = WorkoutPlan.Load(_path);
        Assert.Equal("Recupero completo tra le serie", reloaded.Blocks[0].Note);
        Assert.Equal("", reloaded.Blocks[1].Note);
        // La nota non diventa un esercizio.
        Assert.Equal(exercises, reloaded.Blocks[0].Rows.Count);

        var sheet = OdsSheetReader.Read(_path)[0];
        var note = Find(sheet, "Recupero completo");
        var lastExercise = Find(sheet, "CURL BIL EZ");
        Assert.Equal(lastExercise.Row + 1, note.Row);
        // Allineata alla tabella (che parte dalla colonna B, lasciando la A alle parentesi dei jump set).
        Assert.Equal(Find(sheet, "ESERCIZIO").Col, note.Col);
        // Unita su tutta la larghezza della tabella (da ESERCIZIO a SETT.6).
        var merge = sheet.MergeAt(note.Row, note.Col);
        Assert.NotNull(merge);
        Assert.Equal(Find(sheet, "SETT.6").Col, merge!.Value.Col2);
        var format = sheet.GetCell(note.Row, note.Col)!.Format;
        Assert.Equal(HAlign.Left, format.HAlign);
        Assert.True(format.Background is not { A: > 0 });
        // Testo normale (la nota generale invece resta in grassetto).
        Assert.False(format.Bold);
    }

    [Fact]
    public void BlockNote_StaysNormalText_AfterSavingAgain()
    {
        var plan = WorkoutPlan.Load(_path);
        plan.Note = "Nota generale";
        plan.Blocks[0].Note = "Nota di scheda";
        plan.Save();
        WorkoutPlan.Load(_path).Save();

        var sheet = ReadPrepared(_path);
        var note = Find(sheet, "Nota di scheda");
        var general = Find(sheet, "Nota generale");
        Assert.False(sheet.GetCell(note.Row, note.Col)!.Format.Bold);
        Assert.True(sheet.GetCell(general.Row, general.Col)!.Format.Bold);
        // Stessa grandezza della nota generale, ingrandita una volta sola.
        Assert.Equal(sheet.GetCell(general.Row, general.Col)!.Format.FontSize, sheet.GetCell(note.Row, note.Col)!.Format.FontSize, 1);
    }

    [Fact]
    public void BlockNote_FollowsAddedExercises_AndIsRemovedWhenEmptied()
    {
        var plan = WorkoutPlan.Load(_path);
        plan.Blocks[0].Note = "Nota A";
        plan.Save();

        plan = WorkoutPlan.Load(_path);
        var row = new ExerciseRow(plan.Blocks[0].Headers.Count);
        row[0] = "NUOVO ESERCIZIO";
        plan.Blocks[0].Rows.Add(row);
        plan.Save();

        var sheet = OdsSheetReader.Read(_path)[0];
        Assert.Equal(Find(sheet, "NUOVO ESERCIZIO").Row + 1, Find(sheet, "Nota A").Row);

        plan = WorkoutPlan.Load(_path);
        Assert.Equal("Nota A", plan.Blocks[0].Note);
        plan.Blocks[0].Note = "  ";
        plan.Save();

        sheet = OdsSheetReader.Read(_path)[0];
        Assert.DoesNotContain(sheet.Cells, c => c.Value.Text.Contains("Nota A"));
        // Tra l'ultimo esercizio e la scheda dopo restano solo le righe vuote di separazione.
        Assert.Equal(Find(sheet, "NUOVO ESERCIZIO").Row + 3, Find(sheet, "SCHEDA B").Row);
    }

    [Fact]
    public void BlockNote_OnAddedBlock_IsSaved()
    {
        var plan = WorkoutPlan.Load(_path);
        var block = plan.AddBlock();
        block.Rows[0][0] = "PANCA";
        block.Note = "Nota della scheda nuova";
        plan.Save();

        var reloaded = WorkoutPlan.Load(_path);
        Assert.Equal("Nota della scheda nuova", reloaded.Blocks[^1].Note);
        Assert.Equal(block.Rows.Count, reloaded.Blocks[^1].Rows.Count);
    }

    [Fact]
    public void RemovingBlock_RemovesItsNote()
    {
        var plan = WorkoutPlan.Load(_path);
        plan.Blocks[1].Note = "Nota B da togliere";
        plan.Save();

        plan = WorkoutPlan.Load(_path);
        plan.RemoveBlock(plan.Blocks[1]);
        plan.Save();

        var sheet = OdsSheetReader.Read(_path)[0];
        Assert.DoesNotContain(sheet.Cells, c => c.Value.Text.Contains("Nota B"));
        Assert.Equal(2, WorkoutPlan.Load(_path).Blocks.Count);
    }

    // --- nome dell'atleta ------------------------------------------------------------------

    [Fact]
    public void AthleteName_IsRightUnderTheTrainerHeader()
    {
        var plan = WorkoutPlan.Load(_path);
        plan.Title = "MARIO ROSSI NOVEMBRE-DICEMBRE 2026";
        plan.Save();

        var sheet = OdsSheetReader.Read(_path)[0];
        Assert.Equal(Find(sheet, "tel:").Row + 1, Find(sheet, "MARIO ROSSI").Row);
        // Anche in stampa per un file non ancora risalvato dall'app.
        var original = Path.Combine(Path.GetTempPath(), $"cinnati_note_orig_{Guid.NewGuid():N}.ods");
        File.Copy(TemplatePath, original);
        try
        {
            var printed = WorkoutPlan.ReadForPrint(original);
            Assert.Equal(Find(printed, "tel:").Row + 1, Find(printed, "OTTOBRE - NOVEMBRE").Row);
        }
        finally { File.Delete(original); }
    }

    [Fact]
    public void Logo_KeepsItsSize_BesideTheAthleteName()
    {
        var logo = System.Windows.Media.Imaging.BitmapSource.Create(300, 200, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[300 * 200 * 4], 300 * 4);
        var before = OdsSheetReader.Read(_path)[0];
        WorkoutPrintLayout.Prepare(before, null);
        double heightBefore = SheetRenderer.LogoBounds(before, logo).Height;

        var after = ReadPrepared(_path);
        var bounds = SheetRenderer.LogoBounds(after, logo);
        Assert.True(bounds.Height >= heightBefore * 0.95, $"logo {bounds.Height:0} prima {heightBefore:0}");
        // Accanto al nome: il logo scende fin dentro la riga del nome, senza arrivare alla nota o alle schede.
        var name = Find(after, "OTTOBRE - NOVEMBRE");
        Assert.True(bounds.Bottom > after.RowY(name.Row));
        Assert.True(bounds.Bottom <= after.RowY(name.Row + 1));
    }

    // --- quante note ci stanno -------------------------------------------------------------

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TwoBlocksOf9Exercises_WithLongestNotes_StayOnOnePage_WithoutShrinking(bool addedLater, bool upper)
    {
        var plan = WorkoutPlan.Load(_path);
        WithExercises(plan, 9);
        var note = NoteText(WorkoutBlock.NoteMaxLength, upper);
        if (!addedLater)
            foreach (var block in plan.Blocks) block.Note = note;
        plan.Save();
        if (addedLater)
        {
            // Note aggiunte a un file già salvato (righe già allungate per riempire il foglio).
            plan = WorkoutPlan.Load(_path);
            foreach (var block in plan.Blocks) block.Note = note;
            plan.Save();
        }

        var sheet = ReadPrepared(_path);
        var (scale, fullWidth) = Scales(sheet);
        Assert.Equal(fullWidth, scale, 3);

        // Primo foglio: intestazione, nota generale e le schede A e B con le loro note.
        var first = SheetRenderer.PageChunks(sheet)[0];
        int noteB = sheet.Cells.Where(c => c.Value.Text == note).Select(c => c.Key.Row).Order().ElementAt(1);
        Assert.InRange(Find(sheet, "SCHEDA B").Row, first.Row1, first.Row2);
        Assert.InRange(noteB, first.Row1, first.Row2);
        Assert.True(first.Row2 < Find(sheet, "SCHEDA C").Row);

        // Il file salvato ha la stessa scala.
        var raw = OdsSheetReader.Read(_path)[0];
        Assert.InRange(raw.RowY(first.Row2 + 1) - sheet.RowY(first.Row2 + 1), -1, 1);
    }

    [Fact]
    public void NotesFarBeyondTheLimit_WouldShrinkThePrint()
    {
        // Controllo che il test precedente misuri davvero qualcosa: con note molto più lunghe la stampa si rimpicciolisce.
        var plan = WorkoutPlan.Load(_path);
        WithExercises(plan, 9);
        foreach (var block in plan.Blocks) block.Note = NoteText(WorkoutBlock.NoteMaxLength * 2, upper: true);
        plan.Save();

        var (scale, fullWidth) = Scales(ReadPrepared(_path));
        Assert.True(scale < fullWidth * 0.98, $"scala {scale:0.000}, piena larghezza {fullWidth:0.000}");
    }

    [Fact]
    public void SavingAgain_KeepsTheSameRowHeights()
    {
        var plan = WorkoutPlan.Load(_path);
        WithExercises(plan, 9);
        plan.Blocks[0].Note = NoteText(200);
        plan.Save();
        var first = OdsSheetReader.Read(_path)[0];
        double stretch = WorkoutPrintLayout.AppliedStretch(_path)!.Value;

        WorkoutPlan.Load(_path).Save();
        WorkoutPlan.Load(_path).Save();
        var third = OdsSheetReader.Read(_path)[0];

        Assert.InRange(WorkoutPrintLayout.AppliedStretch(_path)!.Value - stretch, -0.002, 0.002);
        for (int r = first.PrintArea.Row1; r <= first.PrintArea.Row2; r++)
            Assert.InRange(third.RowHeight(r) - first.RowHeight(r), -0.5, 0.5);
    }

    [Fact]
    public void RemovingNotesLater_StretchesTheRowsAgain()
    {
        var plan = WorkoutPlan.Load(_path);
        WithExercises(plan, 9);
        foreach (var block in plan.Blocks) block.Note = NoteText(WorkoutBlock.NoteMaxLength);
        plan.Save();
        double withNotes = WorkoutPrintLayout.AppliedStretch(_path)!.Value;

        plan = WorkoutPlan.Load(_path);
        foreach (var block in plan.Blocks) block.Note = "";
        plan.Save();

        Assert.True(WorkoutPrintLayout.AppliedStretch(_path)!.Value > withNotes);
    }
}
