using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace CinnatiWorkout.Printing;

/// <summary>
/// Parentesi graffa dei jump set: unisce, fuori dalla tabella e appena a sinistra della colonna ESERCIZIO, gli esercizi da
/// eseguire di seguito. Stessa forma e misura nella stampa dall'app e nel file .ods (una forma "path" ancorata alla cella
/// a sinistra del primo esercizio, che arriva fino a quella dell'ultimo).
/// </summary>
public static class JumpSetBrace
{
    /// <summary>Nome della forma nel file: distingue le parentesi scritte dall'app da altre forme.</summary>
    public const string ShapeName = "CinnatiJumpSet";

    /// <summary>Distanza dal bordo sinistro della tabella.</summary>
    static readonly double Gap = Units.FromCm(0.08);
    /// <summary>Distanza dal bordo superiore del primo esercizio e da quello inferiore dell'ultimo.</summary>
    static readonly double InsetY = Units.FromCm(0.1);
    static readonly double Width = Units.FromCm(0.32);
    public static readonly double StrokeWidth = Units.FromCm(0.045);

    static CultureInfo Inv => CultureInfo.InvariantCulture;

    /// <summary>
    /// Riquadro della parentesi nel foglio: <paramref name="range"/> va dal primo all'ultimo esercizio, nella colonna a
    /// sinistra della tabella; la parentesi sta contro il bordo destro di quella colonna (cioè vicino alla tabella).
    /// </summary>
    public static Rect Bounds(Sheet sheet, CellRange range)
    {
        var cells = sheet.CellRect(range);
        double insetY = Math.Min(InsetY, cells.Height / 8);
        double width = Math.Min(Width, Math.Max(1, cells.Width - Gap));
        return new Rect(cells.Right - Gap - width, cells.Y + insetY, width, Math.Max(1, cells.Height - 2 * insetY));
    }

    /// <summary>
    /// Percorso della parentesi (sintassi dei percorsi SVG, valida sia per WPF sia per svg:d nel file) nel riquadro indicato:
    /// parte in alto a destra, scende lungo la metà, fa la punta a sinistra a metà altezza e risale specularmente in basso.
    /// </summary>
    public static string PathData(double x, double y, double width, double height)
    {
        double mid = x + width / 2, right = x + width, center = y + height / 2, bottom = y + height;
        // Curvatura degli angoli e della punta: proporzionata alla larghezza, mai oltre un quarto dell'altezza.
        double r = Math.Min(height / 4, width);
        string P(double px, double py) => px.ToString("0.##", Inv) + "," + py.ToString("0.##", Inv);
        return $"M {P(right, y)} C {P(mid, y)} {P(mid, y)} {P(mid, y + r)} L {P(mid, center - r)} " +
               $"C {P(mid, center)} {P(mid, center)} {P(x, center)} C {P(mid, center)} {P(mid, center)} {P(mid, center + r)} " +
               $"L {P(mid, bottom - r)} C {P(mid, bottom)} {P(mid, bottom)} {P(right, bottom)}";
    }

    public static Geometry Geometry(Rect bounds) =>
        System.Windows.Media.Geometry.Parse(PathData(bounds.X, bounds.Y, bounds.Width, bounds.Height));

    public static void Draw(DrawingContext dc, Sheet sheet, CellRange range)
    {
        var pen = new Pen(Brushes.Black, StrokeWidth) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, pen, Geometry(Bounds(sheet, range)));
    }
}
