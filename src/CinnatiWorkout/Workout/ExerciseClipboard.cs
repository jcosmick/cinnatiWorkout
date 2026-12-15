using System.Text.Json;

namespace CinnatiWorkout.Workout;

/// <summary>
/// Esercizi copiati: i valori per nome di colonna e il jump set (0 = nessuno) di ciascuno. Passano dagli appunti di
/// Windows, così si incollano in un'altra scheda dello stesso file o di un altro file aperto, anche con colonne diverse.
/// </summary>
public sealed record CopiedExercises(IReadOnlyList<string> Headers, IReadOnlyList<CopiedExercise> Rows)
{
    /// <summary>Formato privato degli appunti (JSON); in più si scrive sempre il testo con tabulazioni, per Excel o LibreOffice.</summary>
    public const string Format = "CinnatiWorkout.Exercises";

    public static CopiedExercises From(WorkoutBlock block, IEnumerable<ExerciseRow> rows) =>
        new(block.Headers.ToList(), rows.Select(r => new CopiedExercise(Enumerable.Range(0, r.Count).Select(i => r[i]).ToList(), r.JumpSet)).ToList());

    public string ToJson() => JsonSerializer.Serialize(this);

    public static CopiedExercises? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<CopiedExercises>(json) is { Headers: not null, Rows: not null } c ? c : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Una riga per esercizio, colonne separate da tabulazioni (come le copia un foglio di calcolo).</summary>
    public string ToText() => string.Join("\r\n", Rows.Select(r => string.Join("\t", r.Values.Select(v => v.Replace('\t', ' ').Replace("\r", "").Replace('\n', ' ')))));

    /// <summary>Testo con tabulazioni (es. righe copiate da Excel o LibreOffice): le colonne si prendono in ordine.</summary>
    public static CopiedExercises? FromText(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count == 0) return null;
        return new([], lines.Select(l => new CopiedExercise(l.Split('\t').Select(v => v.Trim()).ToList(), 0)).ToList());
    }

    /// <summary>
    /// Valori di ogni riga riordinati per le colonne di <paramref name="headers"/>: le colonne con lo stesso nome si
    /// abbinano per nome, le altre in ordine; se l'origine non ha intestazioni, tutto in ordine.
    /// </summary>
    public List<string[]> ValuesFor(IReadOnlyList<string> headers)
    {
        var map = new int[headers.Count];
        var used = new HashSet<int>();
        for (int i = 0; i < headers.Count; i++)
        {
            map[i] = Headers.ToList().FindIndex(h => string.Equals(h.Trim(), headers[i].Trim(), StringComparison.OrdinalIgnoreCase));
            if (map[i] >= 0) used.Add(map[i]);
        }
        var free = new Queue<int>(Enumerable.Range(0, Math.Max(Headers.Count, Rows.Max(r => r.Values.Count))).Where(i => !used.Contains(i)));
        for (int i = 0; i < headers.Count; i++)
            if (map[i] < 0) map[i] = free.Count > 0 ? free.Dequeue() : -1;

        return Rows.Select(r => map.Select(m => m >= 0 && m < r.Values.Count ? r.Values[m] : "").ToArray()).ToList();
    }
}

public sealed record CopiedExercise(IReadOnlyList<string> Values, int JumpSet);
