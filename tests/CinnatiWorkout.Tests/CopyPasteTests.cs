using CinnatiWorkout.Workout;
using Xunit;

namespace CinnatiWorkout.Tests;

/// <summary>Copia e incolla di esercizi tra schede (anche di file diversi, tramite gli appunti).</summary>
public sealed class CopyPasteTests
{
    static WorkoutBlock Block(string[] headers, params string[] names)
    {
        var block = new WorkoutBlock { Headers = headers };
        for (int i = 0; i < names.Length; i++) block.InsertRow(i)[0] = names[i];
        return block;
    }

    static string Names(WorkoutBlock block) => string.Join(",", block.Rows.Select(r => r[0]));

    static CopiedExercises RoundTrip(CopiedExercises c) => CopiedExercises.FromJson(c.ToJson())!;

    [Fact]
    public void Paste_KeepsValues_MatchesColumnsByName()
    {
        var source = Block(["ESERCIZIO", "SERIE", "REC"], "PANCA");
        source.Rows[0][1] = "4X8";
        source.Rows[0][2] = "90\"";
        var target = Block(["ESERCIZIO", "REC", "KG", "SERIE"], "SQUAT", "STACCO");

        var pasted = target.PasteRows(1, RoundTrip(CopiedExercises.From(source, source.Rows)));

        Assert.Equal("SQUAT,PANCA,STACCO", Names(target));
        Assert.Same(pasted[0], target.Rows[1]);
        Assert.Equal(["PANCA", "90\"", "", "4X8"], Enumerable.Range(0, 4).Select(i => target.Rows[1][i]));
    }

    [Fact]
    public void Paste_KeepsCopiedJumpSet_AsNewOne()
    {
        var source = Block(["ESERCIZIO", "REC"], "A", "B", "C");
        source.JoinWithNext(0);
        var target = Block(["ESERCIZIO", "REC"], "X", "Y");
        target.JoinWithNext(0);

        target.PasteRows(2, RoundTrip(CopiedExercises.From(source, source.Rows)));

        Assert.Equal("X,Y,A,B,C", Names(target));
        Assert.Equal([(0, 1), (2, 3)], target.JumpSets().ToList());
    }

    [Fact]
    public void Paste_InsideJumpSet_JoinsIt()
    {
        var source = Block(["ESERCIZIO", "REC"], "A");
        var target = Block(["ESERCIZIO", "REC"], "X", "Y");
        target.JoinWithNext(0);

        target.PasteRows(1, CopiedExercises.From(source, source.Rows));

        Assert.Equal("X,A,Y", Names(target));
        Assert.Equal([(0, 2)], target.JumpSets().ToList());
    }

    [Fact]
    public void Paste_TabSeparatedText_FillsColumnsInOrder()
    {
        var target = Block(["ESERCIZIO", "SERIE", "REC"]);
        var copied = CopiedExercises.FromText("PANCA\t4X8\t90\"\r\nREMATORE\t3X10\r\n")!;

        target.PasteRows(0, copied);

        Assert.Equal("PANCA,REMATORE", Names(target));
        Assert.Equal("90\"", target.Rows[0][2]);
        Assert.Equal("3X10", target.Rows[1][1]);
        Assert.Equal("", target.Rows[1][2]);
    }
}
