using System.IO;
using CinnatiWorkout.Skinfold;
using Xunit;

namespace CinnatiWorkout.Tests;

/// <summary>Riepilogo pliche: misure (medie delle pliche e circonferenze) per ogni rilevazione compilata.</summary>
public sealed class MeasureSummaryTests : IDisposable
{
    readonly string _path = Path.Combine(Path.GetTempPath(), $"cinnati_summary_{Guid.NewGuid():N}.xlsx");

    public MeasureSummaryTests() => Templates.CopyTo(Templates.SkinfoldMale, _path);

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void Shows_one_column_per_filled_measurement_with_fold_averages_and_circumferences()
    {
        using var workbook = SkinfoldWorkbook.Load(_path);
        var first = workbook.Measurements[0];
        first.Folds[0].M1 = "10";
        first.Folds[0].M2 = "12";
        first.Folds[0].M3 = "14";
        first.Circumferences[0].Value = "110,5";
        var third = workbook.Measurements[2];
        third.Weight = "70";
        third.Circumferences[2].Value = "80";

        var summary = MeasureSummary.Build(workbook.Measurements);

        Assert.Equal([first, third], summary.Columns);
        Assert.Equal(first.Folds.Count + 1, summary.Folds.Count);
        Assert.Equal(first.Folds[0].Name, summary.Folds[0].Name);
        Assert.Equal([12.0, null], summary.Folds[0].Values);
        Assert.Equal("Totale pliche", summary.Folds[^1].Name);
        Assert.Equal(first.Circumferences.Count, summary.Circumferences.Count);
        Assert.Equal([110.5, null], summary.Circumferences[0].Values);
        Assert.Equal([null, 80.0], summary.Circumferences[2].Values);
    }

    [Fact]
    public void Empty_file_has_no_columns()
    {
        using var workbook = SkinfoldWorkbook.Load(_path);
        Assert.Empty(MeasureSummary.Build(workbook.Measurements).Columns);
    }
}
