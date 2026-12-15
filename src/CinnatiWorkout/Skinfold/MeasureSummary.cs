namespace CinnatiWorkout.Skinfold;

/// <summary>Una misura (plica o circonferenza) con il valore di ogni rilevazione mostrata nel riepilogo.</summary>
public sealed class MeasureSummaryRow(string name, IReadOnlyList<double?> values)
{
    public string Name { get; } = name;
    /// <summary>Un valore per colonna, nello stesso ordine di <see cref="MeasureSummary.Columns"/>.</summary>
    public IReadOnlyList<double?> Values { get; } = values;
}

/// <summary>
/// Tabelle del riepilogo "misure per rilevazione": una riga per plica (media) o circonferenza,
/// una colonna per ogni rilevazione che contiene dati.
/// </summary>
public sealed class MeasureSummary
{
    public required IReadOnlyList<Measurement> Columns { get; init; }
    public required IReadOnlyList<MeasureSummaryRow> Folds { get; init; }
    public required IReadOnlyList<MeasureSummaryRow> Circumferences { get; init; }

    public static MeasureSummary Build(IReadOnlyList<Measurement> measurements)
    {
        var columns = measurements.Where(HasData).ToList();
        if (columns.Count == 0)
            return new MeasureSummary { Columns = columns, Folds = [], Circumferences = [] };

        var template = columns[0];
        var folds = template.Folds
            .Select((f, i) => new MeasureSummaryRow(f.Name, columns.Select(m => m.Folds[i].Average).ToList()))
            .Append(new MeasureSummaryRow("Totale pliche", columns.Select(m => m.Total).ToList()))
            .ToList();
        var circs = template.Circumferences
            .Select((c, i) => new MeasureSummaryRow(c.Name.Length > 0 ? c.Name : $"Circonferenza {i + 1}",
                columns.Select(m => Num.Parse(m.Circumferences[i].Value)).ToList()))
            .ToList();
        return new MeasureSummary { Columns = columns, Folds = folds, Circumferences = circs };
    }

    static bool HasData(Measurement m) =>
        !m.IsEmpty || m.Circumferences.Any(c => Num.Parse(c.Value).HasValue);
}
