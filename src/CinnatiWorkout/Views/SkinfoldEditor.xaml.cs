using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CinnatiWorkout.Skinfold;

namespace CinnatiWorkout.Views;

public partial class SkinfoldEditor : UserControl, IDocumentEditor
{
    SkinfoldWorkbook _workbook;

    public string FilePath => _workbook.FilePath;
    public bool IsDirty => _workbook.IsDirty;
    public event EventHandler? DirtyChanged;

    /// <summary>Nome del foglio (es. "P.3") della rilevazione selezionata.</summary>
    public string? SelectedSheetName => (MeasureList.SelectedItem as Measurement)?.SheetName;

    /// <summary>Il file è stato riscritto sull'altro modello (uomo/donna) e salvato.</summary>
    public event EventHandler<string>? Converted;

    public SkinfoldEditor(SkinfoldWorkbook workbook)
    {
        InitializeComponent();
        _workbook = workbook;
        // Le tabelle del riepilogo non hanno uno scorrimento proprio: la rotellina scorre la pagina.
        foreach (var grid in new[] { TrendGrid, FoldSummaryGrid, CircSummaryGrid })
            grid.PreviewMouseWheel += (_, e) =>
            {
                e.Handled = true;
                SummaryScroller.ScrollToVerticalOffset(SummaryScroller.VerticalOffset - e.Delta / 3.0);
            };
        Bind();
    }

    void Bind()
    {
        DataContext = _workbook;
        _workbook.DirtyChanged += (_, _) => DirtyChanged?.Invoke(this, EventArgs.Empty);
        MaleOption.IsChecked = !_workbook.IsFemale;
        FemaleOption.IsChecked = _workbook.IsFemale;
        RestoreBanner.Visibility = _workbook.CanRestoreLayout ? Visibility.Visible : Visibility.Collapsed;
        if (SummaryTab.IsSelected) RefreshMeasureSummary();
    }

    void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // l'evento risale anche da liste e tabelle interne: interessa solo il cambio di scheda
        if (e.OriginalSource is TabControl && SummaryTab.IsSelected) RefreshMeasureSummary();
    }

    /// <summary>Ricostruisce le tabelle pliche/circonferenze: una colonna per rilevazione compilata.</summary>
    void RefreshMeasureSummary()
    {
        var summary = MeasureSummary.Build(_workbook.Measurements);
        Fill(FoldSummaryGrid, summary.Folds, summary.Columns);
        Fill(CircSummaryGrid, summary.Circumferences, summary.Columns);
        var empty = summary.Columns.Count == 0;
        FoldSummaryCard.Visibility = CircSummaryCard.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        SummaryEmptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    }

    void Fill(DataGrid grid, IReadOnlyList<MeasureSummaryRow> rows, IReadOnlyList<Measurement> columns)
    {
        grid.Columns.Clear();
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = "MISURA",
            Binding = new System.Windows.Data.Binding(nameof(MeasureSummaryRow.Name)),
            Width = new DataGridLength(1.6, DataGridLengthUnitType.Star),
            ElementStyle = (Style)FindResource("CellTextStrong"),
        });
        for (var i = 0; i < columns.Count; i++)
        {
            var m = columns[i];
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = m.Date is { } d ? $"{m.DisplayName.ToUpperInvariant()}\n{d:dd/MM/yyyy}" : m.DisplayName.ToUpperInvariant(),
                Binding = new System.Windows.Data.Binding($"Values[{i}]") { StringFormat = "N1" },
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 90,
                HeaderStyle = (Style)FindResource("CenteredHeader"),
                ElementStyle = (Style)FindResource("CellTextCenter"),
            });
        }
        grid.ItemsSource = rows;
    }

    public void Save() => _workbook.Save();

    void GenderOption_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ChangeGender(sender == FemaleOption);
    }

    void GenderOption_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Space or Key.Enter)) return;
        e.Handled = true;
        ChangeGender(sender == FemaleOption);
    }

    void ChangeGender(bool female)
    {
        if (female == _workbook.IsFemale) return;
        var owner = Window.GetWindow(this)!;
        var target = _workbook.Layout.Other;

        var message = $"Il file verrà riscritto sul modello \"{target.Label}\" ({target.FoldRows.Length} pliche): " +
                      "cambiano formula, immagini e pliche del foglio. Atleta, date, età, peso, circonferenze, note " +
                      "e le pliche presenti in entrambi i modelli vengono mantenuti.";
        var lost = _workbook.LostWhenConverting(target);
        if (lost.Count > 0)
            message += $"\n\nAndranno persi i valori di: {string.Join(", ", lost)}.";
        else if (target.FoldRows.Length > _workbook.Layout.FoldRows.Length)
            message += "\n\nLe pliche in più del nuovo modello saranno da compilare.";
        if (_workbook.IsDirty)
            message += "\n\nAnche le modifiche non salvate verranno salvate.";
        message += "\n\nProcedere?";

        if (MessageDialog.Show(owner, message, $"Passa al modello {target.Label.ToLowerInvariant()}",
                MessageBoxButton.YesNo, lost.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question,
                yesText: "Cambia modello", noText: "Annulla") != MessageBoxResult.Yes)
            return;

        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            var selected = MeasureList.SelectedIndex;
            _workbook = _workbook.ConvertTo(target);
            Bind();
            MeasureList.SelectedIndex = Math.Max(0, selected);
            DirtyChanged?.Invoke(this, EventArgs.Empty);
            Converted?.Invoke(this, target.Label);
        }
        catch (IOException ex)
        {
            MessageDialog.Show(owner, $"Impossibile cambiare modello: {ex.Message}\n\nIl file potrebbe essere aperto in un altro programma.",
                "Cambia modello", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    void RestoreLayout_Click(object sender, RoutedEventArgs e)
    {
        var owner = Window.GetWindow(this)!;
        if (MessageDialog.Show(owner,
                $"Il file verrà ricostruito dal modello originale \"Pliche {_workbook.Layout.Label.ToLowerInvariant()}\": tornano logo e immagini corretti, " +
                "e vengono riportati atleta, date, misure e note di tutte le rilevazioni.\n\nProcedere?",
                "Ripristina immagini", MessageBoxButton.YesNo, MessageBoxImage.Question, yesText: "Ripristina", noText: "Annulla") != MessageBoxResult.Yes)
            return;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            _workbook.RestoreLayoutFromTemplate();
            RestoreBanner.Visibility = Visibility.Collapsed;
        }
        catch (IOException ex)
        {
            MessageDialog.Show(owner, $"Impossibile ripristinare: {ex.Message}\n\nIl file potrebbe essere aperto in un altro programma.",
                "Ripristina immagini", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }
}
