using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using CinnatiWorkout.Printing;
using CinnatiWorkout.Workout;
using Xunit;

namespace CinnatiWorkout.Tests;

/// <summary>Linea sotto il nome dell'atleta: un po' più larga del testo da entrambi i lati, lunga quanto il nome.</summary>
[Collection(LogoCollection.Name)]
public sealed class TitleLineTests : IDisposable
{
    static readonly string TemplatePath = Path.Combine(AppContext.BaseDirectory, "Data", "scheda-allenamento.ods");
    static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";

    readonly string _path = Path.Combine(Path.GetTempPath(), $"cinnati_title_{Guid.NewGuid():N}.ods");

    public TitleLineTests()
    {
        File.Copy(TemplatePath, _path);
        WorkoutPrintLayout.LogoSource = null;
    }

    public void Dispose() => File.Delete(_path);

    (Sheet Sheet, SheetLine Line, (double Left, double Right, double Baseline) Text) Saved(string title)
    {
        var plan = WorkoutPlan.Load(_path);
        plan.Title = title;
        plan.Save();
        var sheet = WorkoutPlan.ReadForPrint(_path);
        WorkoutPrintLayout.Prepare(sheet, WorkoutPrintLayout.AppliedStretch(_path));
        var key = sheet.Cells.First(c => c.Value.Text == title).Key;
        return (sheet, Assert.Single(sheet.Lines), SheetRenderer.TextLine(sheet, key.Row, key.Col)!.Value);
    }

    [Fact]
    public void Line_IsSlightlyWiderThanTheTitle_OnBothSides_AndBelowIt()
    {
        var (_, line, text) = Saved("ANDREA NOVEMBRE-DICEMBRE 2026");
        double overhang = Units.FromCm(0.4);
        Assert.Equal(text.Left - overhang, line.From.X, 0.5);
        Assert.Equal(text.Right + overhang, line.To.X, 0.5);
        Assert.Equal(line.From.Y, line.To.Y);
        Assert.True(line.From.Y > text.Baseline);
    }

    [Fact]
    public void Line_FollowsTheTitleLength_AndIsWrittenOnceInTheFile()
    {
        var shortLine = Saved("ANNA").Line;
        var longLine = Saved("FRANCESCO ROSSI NOVEMBRE-DICEMBRE 2026").Line;
        Assert.True(longLine.To.X - longLine.From.X > 3 * (shortLine.To.X - shortLine.From.X));
        // Centrate allo stesso modo (il titolo è centrato).
        Assert.Equal((shortLine.From.X + shortLine.To.X) / 2, (longLine.From.X + longLine.To.X) / 2, 1);

        using var zip = ZipFile.OpenRead(_path);
        using var stream = zip.GetEntry("content.xml")!.Open();
        Assert.Single(XDocument.Load(stream).Descendants(Draw + "line"), l => (string?)l.Attribute(Draw + "name") == "CinnatiLinea");
    }
}
