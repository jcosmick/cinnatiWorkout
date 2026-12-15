using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CinnatiWorkout.Skinfold;
using CinnatiWorkout.Workout;

namespace CinnatiWorkout.Views;

public partial class WorkoutEditor : UserControl, IDocumentEditor
{
    static readonly Regex BlockLetter = new(@"SCHEDA\s+(\w+)", RegexOptions.IgnoreCase);

    readonly WorkoutPlan _plan;

    public string FilePath => _plan.FilePath;
    public bool IsDirty => _plan.IsDirty;
    public event EventHandler? DirtyChanged;

    public WorkoutEditor(WorkoutPlan plan)
    {
        InitializeComponent();
        _plan = plan;
        DataContext = plan;
        AddBlockButton.IsEnabled = plan.CanAddBlock;
        plan.DirtyChanged += (_, _) => DirtyChanged?.Invoke(this, EventArgs.Empty);
        plan.Blocks.CollectionChanged += (_, _) => BuildBlocks();
        BuildBlocks();
    }

    public void Save()
    {
        CommitEdits();
        _plan.Save();
    }

    void BuildBlocks()
    {
        BlocksPanel.Children.Clear();
        foreach (var block in _plan.Blocks) BlocksPanel.Children.Add(BuildBlock(block));
        UpdateCounts();
    }

    void UpdateCounts()
    {
        int blocks = _plan.Blocks.Count;
        int exercises = _plan.Blocks.Sum(b => b.Rows.Count(r => !string.IsNullOrWhiteSpace(r[0])));
        BlockCountText.Text = blocks == 1 ? "1 scheda" : $"{blocks} schede";
        ExerciseCountText.Text = exercises == 1 ? "1 esercizio" : $"{exercises} esercizi";
    }

    UIElement BuildBlock(WorkoutBlock block)
    {
        // Altezza riga automatica: le note lunghe vanno a capo e restano interamente visibili.
        var grid = new DataGrid { ItemsSource = block.Rows, Tag = block, RowHeight = double.NaN, MinRowHeight = 38 };
        for (int i = 0; i < block.Headers.Count; i++)
        {
            var header = block.Headers[i];
            bool isName = i == 0;
            bool isShort = header is "REC" or "KG";
            // Le colonne con testi più lunghi (es. "TEST 6 + 2X4") ricevono più spazio.
            int longest = block.Rows.Select(r => r[i].Length).Append(header.Length).Max();
            double weight = Math.Clamp(longest / 6.5, 1, 2.2);
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = header.ToUpper(Num.Culture),
                Binding = new Binding($"[{i}]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
                // ESERCIZIO prende anche lo spazio della vecchia colonna NOTE.
                Width = isName ? new DataGridLength(3.2, DataGridLengthUnitType.Star)
                      : isShort ? new DataGridLength(68)
                      : new DataGridLength(weight, DataGridLengthUnitType.Star),
                MinWidth = isName ? 250 : Math.Max(60, longest * 7.5 + 24),
                ElementStyle = (Style)FindResource(isName ? "CellTextWrapStrong" : "CellTextWrap"),
                EditingElementStyle = (Style)FindResource("CellEditorWrap"),
            });
        }
        grid.Columns.Add(new DataGridTemplateColumn
        {
            CellTemplate = (DataTemplate)FindResource("RowActions"),
            Width = new DataGridLength(90),
            IsReadOnly = true,
        });
        SetupClipboard(grid, block);
        // La griglia non ha uno scorrimento proprio: la rotellina scorre la pagina.
        grid.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - e.Delta / 3.0);
        };

        // Intestazione della card: lettera, nome modificabile, conteggio, azioni.
        var letter = new TextBlock
        {
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var badge = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(10),
            Child = letter,
        };
        letter.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
        badge.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");

        var nameBox = new TextBox { Style = (Style)FindResource("InlineTitleBox"), MinWidth = 160, HorizontalAlignment = HorizontalAlignment.Left };
        nameBox.SetBinding(TextBox.TextProperty, new Binding(nameof(WorkoutBlock.Name)) { Source = block, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        var count = new TextBlock { Style = (Style)FindResource("Muted") };
        var titles = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(nameBox);
        titles.Children.Add(count);

        void Refresh()
        {
            var match = BlockLetter.Match(block.Name);
            letter.Text = match.Success ? match.Groups[1].Value.ToUpper(Num.Culture) : block.Name.Trim().FirstOrDefault().ToString();
            int n = block.Rows.Count(r => !string.IsNullOrWhiteSpace(r[0]));
            count.Text = n == 1 ? "1 esercizio" : $"{n} esercizi";
            UpdateCounts();
        }
        block.PropertyChanged += (_, _) => Refresh();
        block.Rows.CollectionChanged += (_, _) => Refresh();
        foreach (var row in block.Rows) row.PropertyChanged += (_, _) => Refresh();
        block.Rows.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null)
                foreach (ExerciseRow row in e.NewItems) row.PropertyChanged += (_, _) => Refresh();
        };
        Refresh();

        var deleteBlock = new Button { Style = (Style)FindResource("DangerIconButton"), Tag = "", ToolTip = "Elimina scheda" };
        deleteBlock.Click += (_, _) => RemoveBlock(block);

        var headerBar = new Grid { Margin = new Thickness(20, 16, 14, 14) };
        headerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerBar.Children.Add(badge);
        Grid.SetColumn(titles, 1);
        headerBar.Children.Add(titles);
        Grid.SetColumn(deleteBlock, 2);
        deleteBlock.VerticalAlignment = VerticalAlignment.Top;
        headerBar.Children.Add(deleteBlock);

        var addRow = new Button
        {
            Style = (Style)FindResource("AccentGhostButton"),
            Tag = "",
            Content = "Aggiungi esercizio",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(10, 8, 10, 10),
        };
        addRow.Click += (_, _) => AddRow(block, grid);

        var body = new StackPanel();
        body.Children.Add(headerBar);
        body.Children.Add(BuildJumpSetGutter(block, grid));
        body.Children.Add(addRow);
        body.Children.Add(BuildBlockNote(block));

        return new Border
        {
            Style = (Style)FindResource("Card"),
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 20),
            Child = body,
        };
    }

    // --- jump set ------------------------------------------------------------------------------

    const double GutterWidth = 30;

    /// <summary>
    /// Tabella con, a sinistra, la colonna dei jump set: una parentesi graffa per ogni jump set (clic → menu "Separa")
    /// e, passando con il mouse vicino al confine tra due esercizi, il pulsante catena che li unisce (o forbici, se sono
    /// già uniti, per separarli lì).
    /// </summary>
    UIElement BuildJumpSetGutter(WorkoutBlock block, DataGrid grid)
    {
        var gutter = new Canvas { Width = GutterWidth, Background = Brushes.Transparent };
        var braces = new Canvas { IsHitTestVisible = true };
        gutter.Children.Add(braces);

        var link = new Button { Style = (Style)FindResource("IconButton"), Width = 24, Height = 24, FontSize = 12, Visibility = Visibility.Collapsed };
        link.SetResourceReference(BackgroundProperty, "SurfaceBrush");
        Panel.SetZIndex(link, 1);
        gutter.Children.Add(link);

        var host = new Grid { Background = Brushes.Transparent };
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(GutterWidth) });
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        host.Children.Add(gutter);
        Grid.SetColumn(grid, 1);
        host.Children.Add(grid);

        // Posizione verticale (nella colonna a sinistra) di ogni esercizio: si ridisegna solo quando cambia qualcosa.
        List<(double Top, double Bottom)> RowBounds()
        {
            var bounds = new List<(double, double)>();
            for (int i = 0; i < block.Rows.Count; i++)
            {
                if (grid.ItemContainerGenerator.ContainerFromIndex(i) is not DataGridRow { IsLoaded: true } row) return [];
                double top = row.TranslatePoint(new Point(0, 0), gutter).Y;
                bounds.Add((top, top + row.ActualHeight));
            }
            return bounds;
        }

        var rows = new List<(double Top, double Bottom)>();
        int boundary = -1;

        void PlaceLink()
        {
            if (boundary < 0 || boundary + 1 >= rows.Count)
            {
                link.Visibility = Visibility.Collapsed;
                return;
            }
            bool joined = block.IsJoinedWithNext(boundary);
            link.Tag = joined ? "" : "";
            link.ToolTip = joined ? "Separa qui il jump set" : "Unisci in un jump set";
            Canvas.SetLeft(link, (GutterWidth - link.Width) / 2);
            Canvas.SetTop(link, rows[boundary].Bottom - link.Height / 2);
            link.Visibility = Visibility.Visible;
        }

        void Redraw()
        {
            rows = RowBounds();
            braces.Children.Clear();
            if (rows.Count == block.Rows.Count)
                foreach (var (first, last) in block.JumpSets())
                    braces.Children.Add(BuildBrace(block, grid, first, rows[first].Top, rows[last].Bottom));
            PlaceLink();
        }

        // Si ridisegna solo quando le posizioni degli esercizi possono essere cambiate: un esercizio cambia altezza
        // (testo che va a capo mentre si scrive, cella in modifica), la tabella cambia misura, o cambiano i jump set
        // (ogni aggiunta, rimozione o spostamento di esercizi li rinormalizza). Più eventi di fila fanno un solo
        // ridisegno, a layout finito. (LayoutUpdated scatterebbe a ogni passaggio di layout della finestra, a ogni tasto.)
        bool pending = false;
        void ScheduleRedraw()
        {
            if (pending) return;
            pending = true;
            Dispatcher.InvokeAsync(() =>
            {
                pending = false;
                Redraw();
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }

        SizeChangedEventHandler rowSizeChanged = (_, _) => ScheduleRedraw();
        grid.LoadingRow += (_, e) =>
        {
            // Una riga può essere caricata più volte: il gestore si collega una volta sola.
            e.Row.SizeChanged -= rowSizeChanged;
            e.Row.SizeChanged += rowSizeChanged;
        };
        grid.SizeChanged += (_, _) => ScheduleRedraw();
        grid.Loaded += (_, _) => ScheduleRedraw();
        block.JumpSetsChanged += (_, _) => ScheduleRedraw();

        // Il confine più vicino al mouse: la metà superiore di un esercizio indica quello sopra, la metà inferiore quello sotto.
        host.MouseMove += (_, e) =>
        {
            double y = e.GetPosition(gutter).Y;
            int hovered = rows.FindIndex(r => y >= r.Top && y < r.Bottom);
            int next = hovered < 0 ? -1 : y < (rows[hovered].Top + rows[hovered].Bottom) / 2 ? hovered - 1 : hovered;
            if (next == boundary) return;
            boundary = next;
            PlaceLink();
        };
        host.MouseLeave += (_, _) =>
        {
            boundary = -1;
            PlaceLink();
        };
        link.Click += (_, _) =>
        {
            if (boundary < 0) return;
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            if (block.IsJoinedWithNext(boundary)) block.SplitAfter(boundary);
            else block.JoinWithNext(boundary);
        };
        return host;
    }

    /// <summary>Parentesi di un jump set nella colonna a sinistra, dall'alto del primo esercizio al fondo dell'ultimo.</summary>
    FrameworkElement BuildBrace(WorkoutBlock block, DataGrid grid, int first, double top, double bottom)
    {
        double height = Math.Max(10, bottom - top - 8);
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(Printing.JumpSetBrace.PathData(0, 0, 9, height)),
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
        };
        path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AccentBrush");

        var ungroup = new MenuItem { Header = "Separa jump set", Tag = "" };
        ungroup.Click += (_, _) =>
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            block.Ungroup(first);
        };
        var area = new Border
        {
            Width = GutterWidth,
            Height = bottom - top,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = "Jump set: clic per separare",
            Child = path,
            ContextMenu = new ContextMenu { Items = { ungroup } },
        };
        area.MouseLeftButtonUp += (_, e) =>
        {
            area.ContextMenu.PlacementTarget = area;
            area.ContextMenu.IsOpen = true;
            e.Handled = true;
        };
        Canvas.SetTop(area, top);
        return area;
    }

    /// <summary>
    /// Nota della scheda (stampata sotto la tabella), con il conteggio dei caratteri: oltre
    /// <see cref="WorkoutBlock.NoteMaxLength"/> due schede non starebbero più su un foglio senza rimpicciolire la stampa.
    /// </summary>
    UIElement BuildBlockNote(WorkoutBlock block)
    {
        var label = new TextBlock { Text = "NOTE SCHEDA", Style = (Style)FindResource("FieldLabel") };
        var counter = new TextBlock { Style = (Style)FindResource("Muted"), HorizontalAlignment = HorizontalAlignment.Right };
        var labels = new Grid();
        labels.Children.Add(label);
        labels.Children.Add(counter);

        // Senza "a capo" manuali: ogni a capo consumerebbe una riga intera e il limite di caratteri non basterebbe più.
        var box = new TextBox
        {
            AcceptsReturn = false,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 40,
            VerticalContentAlignment = VerticalAlignment.Top,
            MaxLength = WorkoutBlock.NoteMaxLength,
            Margin = new Thickness(0, 5, 0, 0),
        };
        box.SetBinding(TextBox.TextProperty, new Binding(nameof(WorkoutBlock.Note)) { Source = block, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        var hint = new TextBlock
        {
            Text = "Es. Recupero completo tra le serie pesanti, ultima serie a cedimento…",
            IsHitTestVisible = false,
            Margin = new Thickness(11, 14, 0, 0),
            FontStyle = FontStyles.Italic,
            Foreground = (Brush)FindResource("SubtleBrush"),
        };
        var field = new Grid();
        field.Children.Add(box);
        field.Children.Add(hint);

        void Refresh()
        {
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            counter.Text = $"{box.Text.Length}/{WorkoutBlock.NoteMaxLength}";
        }
        box.TextChanged += (_, _) => Refresh();
        Refresh();

        var panel = new StackPanel { Margin = new Thickness(20, 0, 20, 18) };
        panel.Children.Add(labels);
        panel.Children.Add(field);
        return panel;
    }

    // --- copia e incolla esercizi ---------------------------------------------------------------

    /// <summary>
    /// Copia e incolla di esercizi interi (una o più righe selezionate, con Ctrl/Maiusc): Ctrl+C / Ctrl+V o tasto destro.
    /// Passano dagli appunti di Windows, quindi si incollano in un'altra scheda o in un altro file; durante la modifica di
    /// una cella Ctrl+C / Ctrl+V restano quelli del testo.
    /// </summary>
    void SetupClipboard(DataGrid grid, WorkoutBlock block)
    {
        grid.SelectionMode = DataGridSelectionMode.Extended;
        ExerciseRow? anchor = null;

        var copy = new MenuItem { Header = "Copia esercizi", Tag = "", InputGestureText = "Ctrl+C" };
        copy.Click += (_, _) => CopyRows(grid, block);
        var paste = new MenuItem { Header = "Incolla sotto", Tag = "", InputGestureText = "Ctrl+V" };
        paste.Click += (_, _) => PasteRows(grid, block);
        var menu = new ContextMenu { Items = { copy, paste } };
        menu.Opened += (_, _) =>
        {
            int n = grid.SelectedItems.Count;
            copy.Header = n == 1 ? "Copia esercizio" : $"Copia {n} esercizi";
            copy.IsEnabled = n > 0;
            paste.IsEnabled = ReadClipboard() != null;
        };
        grid.ContextMenu = menu;

        // Il tasto destro su una riga non selezionata seleziona quella (su una già selezionata tiene la selezione multipla).
        grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (RowAt(e.OriginalSource) is { IsSelected: false } row)
            {
                grid.CommitEdit(DataGridEditingUnit.Row, true);
                grid.SelectedItems.Clear();
                row.IsSelected = true;
                anchor = row.Item as ExerciseRow;
            }
        };

        // Un clic normale su una cella entra in modifica del testo (vedi App.BeginEditOnClick). Ctrl+clic e Maiusc+clic
        // invece selezionano righe intere, senza modificare: Ctrl aggiunge o toglie una riga, Maiusc seleziona fino a lì.
        // Si gestisce qui (la griglia riceve l'evento prima della cella), così la cella non entra in modifica.
        grid.PreviewMouseLeftButtonDown += (_, e) =>
        {
            var modifiers = Keyboard.Modifiers;
            if (modifiers is not (ModifierKeys.Control or ModifierKeys.Shift)) return;
            if (RowAt(e.OriginalSource) is not { Item: ExerciseRow row } container || e.OriginalSource is DependencyObject d && IsInButton(d)) return;
            e.Handled = true;
            grid.CommitEdit(DataGridEditingUnit.Row, true);

            if (modifiers == ModifierKeys.Shift && anchor != null && block.Rows.Contains(anchor))
            {
                int from = block.Rows.IndexOf(anchor), to = block.Rows.IndexOf(row);
                grid.SelectedItems.Clear();
                for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++) grid.SelectedItems.Add(block.Rows[i]);
            }
            else
            {
                if (container.IsSelected && grid.SelectedItems.Count > 0 && modifiers == ModifierKeys.Control) grid.SelectedItems.Remove(row);
                else grid.SelectedItems.Add(row);
                anchor = row;
            }
            // Il focus sulla griglia (non su una cella), così Ctrl+C / Ctrl+V copiano gli esercizi e non il testo.
            Keyboard.Focus(grid);
        };
        // Un clic normale riparte da quella riga per Maiusc+clic.
        grid.SelectionChanged += (_, _) =>
        {
            if (grid.SelectedItems.Count == 1) anchor = grid.SelectedItem as ExerciseRow;
        };

        grid.PreviewKeyDown += (_, e) =>
        {
            // In modifica di una cella copia/incolla il testo.
            if (e.OriginalSource is TextBox || Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.C && grid.SelectedItems.Count > 0)
            {
                CopyRows(grid, block);
                e.Handled = true;
            }
            else if (e.Key == Key.V)
            {
                e.Handled = PasteRows(grid, block);
            }
        };
    }

    static DataGridRow? RowAt(object source)
    {
        var node = source as DependencyObject;
        while (node != null && node is not DataGridRow) node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node as DataGridRow;
    }

    static bool IsInButton(DependencyObject node)
    {
        for (DependencyObject? n = node; n != null && n is not DataGridRow; n = n is Visual ? VisualTreeHelper.GetParent(n) : LogicalTreeHelper.GetParent(n))
            if (n is Button) return true;
        return false;
    }

    static void CopyRows(DataGrid grid, WorkoutBlock block)
    {
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        var rows = block.Rows.Where(grid.SelectedItems.Contains).ToList();
        if (rows.Count == 0) return;
        var copied = CopiedExercises.From(block, rows);
        var data = new DataObject();
        data.SetData(CopiedExercises.Format, copied.ToJson());
        data.SetText(copied.ToText());
        try { Clipboard.SetDataObject(data, copy: true); }
        catch (System.Runtime.InteropServices.COMException) { /* appunti occupati da un'altra app: si riprova con un altro Ctrl+C */ }
    }

    /// <summary>Incolla sotto l'ultimo esercizio selezionato (in fondo se non ce n'è). false se negli appunti non c'è niente da incollare.</summary>
    static bool PasteRows(DataGrid grid, WorkoutBlock block)
    {
        if (ReadClipboard() is not { Rows.Count: > 0 } copied) return false;
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        int index = grid.SelectedItems.Count > 0 ? grid.SelectedItems.Cast<ExerciseRow>().Max(block.Rows.IndexOf) + 1 : block.Rows.Count;
        var pasted = block.PasteRows(index, copied);
        grid.SelectedItems.Clear();
        foreach (var row in pasted) grid.SelectedItems.Add(row);
        grid.UpdateLayout();
        grid.ScrollIntoView(pasted[^1]);
        grid.Focus();
        return true;
    }

    static CopiedExercises? ReadClipboard()
    {
        try
        {
            if (Clipboard.GetData(CopiedExercises.Format) is string json && CopiedExercises.FromJson(json) is { } own) return own;
            return Clipboard.ContainsText() ? CopiedExercises.FromText(Clipboard.GetText()) : null;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    static void AddRow(WorkoutBlock block, DataGrid grid)
    {
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        int index = grid.SelectedIndex >= 0 ? grid.SelectedIndex + 1 : block.Rows.Count;
        // Aggiunto in mezzo a un jump set, ne fa parte.
        var row = block.InsertRow(index);
        grid.SelectedItem = row;
        grid.UpdateLayout();
        grid.ScrollIntoView(row);
        grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[0]);
        grid.Focus();
        grid.BeginEdit();
    }

    // --- azioni di riga (dal template RowActions) ----------------------------------------

    void MoveUp_Click(object sender, RoutedEventArgs e) => MoveRow(sender, -1);
    void MoveDown_Click(object sender, RoutedEventArgs e) => MoveRow(sender, +1);

    void DeleteRow_Click(object sender, RoutedEventArgs e)
    {
        if (RowContext(sender) is not (DataGrid grid, WorkoutBlock block, ExerciseRow row)) return;
        grid.CancelEdit();
        block.Rows.Remove(row);
    }

    static void MoveRow(object sender, int delta)
    {
        if (RowContext(sender) is not (DataGrid grid, WorkoutBlock block, ExerciseRow row)) return;
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        // I jump set restano interi: si scavalcano o si spostano tutti insieme.
        if (block.MoveRow(block.Rows.IndexOf(row), delta) < 0) return;
        grid.SelectedItem = row;
    }

    static (DataGrid Grid, WorkoutBlock Block, ExerciseRow Row)? RowContext(object sender)
    {
        if (sender is not FrameworkElement { DataContext: ExerciseRow row } element) return null;
        DependencyObject? node = element;
        while (node != null && node is not DataGrid) node = VisualTreeHelper.GetParent(node);
        return node is DataGrid { Tag: WorkoutBlock block } grid ? (grid, block, row) : null;
    }

    // --- schede ----------------------------------------------------------------------------

    void RemoveBlock(WorkoutBlock block)
    {
        if (MessageDialog.Show(Window.GetWindow(this)!, $"Eliminare \"{block.Name}\" con tutti i suoi esercizi?", "Elimina scheda",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No, yesText: "Elimina", noText: "Annulla", danger: true) == MessageBoxResult.Yes)
            _plan.RemoveBlock(block);
    }

    void AddBlock_Click(object sender, RoutedEventArgs e)
    {
        _plan.AddBlock();
        Dispatcher.InvokeAsync(() => Scroller.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void CommitEdits()
    {
        foreach (var grid in BlocksPanel.Children.OfType<Border>().Select(b => b.Child).OfType<StackPanel>()
                     .SelectMany(p => p.Children.OfType<Grid>()).SelectMany(g => g.Children.OfType<DataGrid>()))
            grid.CommitEdit(DataGridEditingUnit.Row, true);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) CommitEdits();
        base.OnPreviewKeyDown(e);
    }
}
