using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CouchbaseInsight.Services;
using CouchbaseInsight.ViewModels;

namespace CouchbaseInsight;

public partial class MainWindow
{
    private bool _navigation = true;

    private void PageStrip_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || sender is not ListBox { SelectedItem: WorkspaceTab page } list ||
            !vm.Tabs.Contains(page)) return;
        if (vm.CurrentTab != page) vm.SelectTab(page);
        list.ScrollIntoView(vm.CurrentTab);
    }

    private void Workspace_Key(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.IsWriteConfirmVisible || vm.IsActivityVisible) return;
        var mods = Keyboard.Modifiers;
        bool queryKey = e.Key == Key.F5 || (mods == ModifierKeys.Control && e.Key is Key.Enter or Key.S);
        if (vm.SelectedTabIndex != 0 && queryKey)
        {
            e.Handled = true;
            return;
        }
        if (vm.IsConnectionPanelOpen)
        {
            if (e.Key == Key.Escape) vm.IsConnectionPanelOpen = false;
            else if (!queryKey) return;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.Tab)
            vm.SelectTab(vm.Tabs[(vm.Tabs.IndexOf(vm.CurrentTab) + 1) % vm.Tabs.Count]);
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.P) ShowPalette(vm);
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.E) vm.ToggleExplorerCommand.Execute(null);
        else if (mods == ModifierKeys.Control && e.Key == Key.B) ToggleNavigation(vm);
        else if (mods == ModifierKeys.Control && e.Key == Key.T) vm.NewQueryCommand.Execute(null);
        else if (mods == ModifierKeys.Control && e.Key == Key.W) vm.CloseTabCommand.Execute(vm.CurrentTab);
        else if (mods == ModifierKeys.Control && e.Key == Key.H) ShowHistory(vm);
        else return;
        e.Handled = true;
    }

    private void Explorer_Menu(object sender, ContextMenuEventArgs e)
    {
        if (sender is TreeViewItem { DataContext: CatalogResult node } item)
            ShowPathMenu(item, node, e);
    }

    internal void ShowPathMenu(FrameworkElement item, CatalogResult node, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (DataContext is not MainViewModel vm || vm.IsProjectBusy || !vm.CanChangePage) return;
        var menu = new ContextMenu { PlacementTarget = item };
        menu.SetResourceReference(BackgroundProperty, "Brush.Surface");
        menu.SetResourceReference(ForegroundProperty, "Brush.Text");
        void Add(string label, ExplorerDestination destination)
        {
            var action = new MenuItem { Header = label };
            action.Click += async (_, _) => await vm.NavigateAsync(node, destination);
            menu.Items.Add(action);
        }
        if (node.Collection != null)
        {
            Add("Open in new query", ExplorerDestination.Query);
            Add("Browse in new Documents tab", ExplorerDestination.Documents);
        }
        Add("Open in new Schema tab", ExplorerDestination.Schema);
        menu.IsOpen = true;
    }

    private async void PathAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: CatalogResult node, Tag: string action } &&
            DataContext is MainViewModel vm && Enum.TryParse<ExplorerDestination>(action, out var destination))
            await vm.NavigateAsync(node, destination);
    }

    private async void Explorer_Open(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || sender is not FrameworkElement { DataContext: CatalogResult node } ||
            DataContext is not MainViewModel vm) return;
        e.Handled = true;
        await vm.NavigateAsync(node, node.Collection == null ? ExplorerDestination.Schema : ExplorerDestination.Query);
    }

    private async void Explorer_Key(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TreeViewItem { DataContext: CatalogResult node } ||
            DataContext is not MainViewModel vm) return;
        e.Handled = true;
        await vm.NavigateAsync(node, node.Collection == null ? ExplorerDestination.Schema : ExplorerDestination.Query);
    }

    private void ExtractVariable_Click(object sender, RoutedEventArgs e)
    {
        if (StatementEditor.IsReadOnly || StatementEditor.DataContext is not QueryEditorViewModel editor ||
            editor.Suggestion is not { } item || !editor.TryExtract(out var name, out var json)) return;
        var document = StatementEditor.Document;
        using (document.RunUpdate())
        {
            document.UndoStack.Push(new VariableEdit(editor, editor.Variables, json));
            editor.Variables = json;
            document.Replace(item.Offset, item.Literal.Length, "$" + name);
        }
        editor.ShowVariable(name);
        StatementEditor.Select(item.Offset, name.Length + 1);
        StatementEditor.Focus();
    }

    private sealed class VariableEdit(QueryEditorViewModel editor, string before, string after)
        : ICSharpCode.AvalonEdit.Document.IUndoableOperation
    {
        public void Undo() { if (editor.Variables == after) editor.LoadVariables(before); }
        public void Redo() { if (editor.Variables == before) editor.LoadVariables(after); }
    }

    private void Format_Click(object sender, RoutedEventArgs e) => FormatStatement();

    private void FormatStatement()
    {
        if (StatementEditor.IsReadOnly) return;
        var document = StatementEditor.Document;
        var formatted = SqlText.FormatClauses(document.Text);
        if (formatted != document.Text)
        {
            int caret = StatementEditor.CaretOffset;
            document.Replace(0, document.TextLength, formatted);
            StatementEditor.CaretOffset = Math.Min(caret, document.TextLength);
        }
        StatementEditor.Focus();
    }

    private void VariableChosen(string name)
    {
        foreach (var reference in QueryParameters.References(StatementEditor.Text))
        {
            if (reference.Name != name) continue;
            StatementEditor.Select(reference.Offset, name.Length + 1);
            StatementEditor.TextArea.Caret.BringCaretToView();
            return;
        }
        // An unused variable must not leave the previous reference selected.
        StatementEditor.Select(StatementEditor.CaretOffset, 0);
    }

    private void QueryMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.IsOpen = true;
    }

    private void Panels_Click(object sender, RoutedEventArgs e) => ToggleNavigation((MainViewModel)DataContext);
    private void History_Click(object sender, RoutedEventArgs e) => ShowHistory((MainViewModel)DataContext);
    private void Saved_Click(object sender, RoutedEventArgs e)
    {
        var vm = (MainViewModel)DataContext;
        vm.ExplorerVisible = true;
        vm.HistoryVisible = false;
    }

    private void DismissConnection(object sender, MouseButtonEventArgs e) =>
        ((MainViewModel)DataContext).IsConnectionPanelOpen = false;

    private void History_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || sender is not ListBox list ||
            DataContext is not MainViewModel vm || e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(list, source) is not ListBoxItem { Content: HistoryEntry entry } row) return;

        // Open and Run again have their own commands.
        for (var node = source; node != row && node != null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
            if (node is Button) return;

        e.Handled = true;
        vm.OpenHistoryCommand.Execute(entry);
    }

    private void OpenSaved_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox list && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(list, source) is ListBoxItem &&
            DataContext is MainViewModel vm && vm.CanChangePage) vm.SelectedTabIndex = 0;
    }
    private void Palette_Click(object sender, RoutedEventArgs e) => ShowPalette((MainViewModel)DataContext);

    private void ShowHistory(MainViewModel vm)
    {
        vm.ExplorerVisible = true;
        vm.HistoryVisible = true;
        Dispatcher.InvokeAsync(() =>
        {
            if (HistorySearch.IsVisible && DataContext == vm)
            {
                HistorySearch.Focus();
                HistorySearch.SelectAll();
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void ShowPalette(MainViewModel vm)
    {
        var actions = new List<PaletteAction>();
        void Command(string title, ICommand command, string keys = "")
        {
            if (command.CanExecute(null)) actions.Add(new(title, () => command.Execute(null), keys));
        }
        string[] sections = ["Query", "Schema explorer", "Documents", "Project catalog", "Find by ID"];
        for (int i = 0; i < sections.Length; i++)
        {
            int index = i;
            actions.Add(new("Go to  /  " + sections[index], () => vm.SelectedTabIndex = index));
        }
        var explorer = new PaletteAction("Toggle database explorer", () => vm.ToggleExplorerCommand.Execute(null), "Ctrl+Shift+E");
        actions.Add(explorer);
        actions.Add(new("Toggle navigator panels", () => ToggleNavigation(vm), "Ctrl+B"));
        actions.Add(new("Query history", () => ShowHistory(vm), "Ctrl+H"));
        actions.Add(new("Query  /  Toggle builder", () => { vm.SelectedTabIndex = 0; vm.BuilderVisible = !vm.BuilderVisible; }));
        actions.Add(new("Query  /  Toggle details", () => { vm.SelectedTabIndex = 0; vm.DetailsVisible = !vm.DetailsVisible; }));
        actions.Add(new("Query  /  Toggle row inspector", () =>
        {
            vm.SelectedTabIndex = 0;
            vm.ShowQueryTable = vm.QueryRows.Count > 0;
            vm.InspectorVisible = !vm.InspectorVisible;
        }));
        if (vm.CanChangePage)
        {
            actions.Add(new("New Documents tab", () => vm.NewLiveTabCommand.Execute("2")));
            actions.Add(new("New Schema tab", () => vm.NewLiveTabCommand.Execute("1")));
            Command("New query tab", vm.NewQueryCommand, "Ctrl+T");
            actions.Add(new("Close current tab", () => vm.CloseTabCommand.Execute(vm.CurrentTab), "Ctrl+W"));
            foreach (var page in vm.Tabs)
                actions.Add(new("Switch tab  /  " + page.Title, () => vm.SelectTab(page)));
        }
        if (vm.SelectedTabIndex == 0)
        {
            Command("Save query", vm.SaveQueryCommand, "Ctrl+S");
            Command("Run current query", vm.RunQueryCommand, "F5");
            actions.Add(new("Format SQL++ clauses", FormatStatement));
        }
        foreach (var tab in vm.RunningTabs)
            actions.Add(new("Cancel  /  " + tab.Title, () => vm.CancelTabCommand.Execute(tab)));
        Command("Copy result JSON", vm.CopyQueryResultCommand);
        Command("Toggle connection form", vm.ToggleConnectionPanelCommand);
        Command("Options", vm.OpenOptionsCommand);
        Command("Refresh live collections", vm.LoadDocumentCollectionsCommand);
        Command("Refresh project catalog", vm.RefreshCatalogCommand);
        var palette = new CommandPalette(actions) { Owner = this };
        if (palette.ShowDialog() == true && DataContext == vm)
        {
            palette.Choice?.Run();
        }
    }

    private void ToggleNavigation(MainViewModel vm) => vm.ExplorerVisible = !vm.ExplorerVisible;

    private void Workbench_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Reserve the rail, splitter and the minimum usable editor width when shrinking.
        var columns = Workbench.ColumnDefinitions;
        SavedWidth.MaxWidth = Math.Clamp(e.NewSize.Width - columns[0].ActualWidth -
            SavedSplitter.Width - columns[3].MinWidth, 210, 420);
    }

    private void SetNavigation(bool visible, WorkspaceLayout layout)
    {
        if (_navigation && !visible && SavedWidth.Width.Value > 0) layout.Saved = SavedWidth.Width.Value;
        if (visible && ActualWidth < 1220) Documents.SetBrowser(false);
        _navigation = visible;
        DatabaseDock.Visibility = SavedSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SavedWidth.MinWidth = visible ? 210 : 0;
        SavedWidth.Width = new GridLength(visible ? Math.Clamp(layout.Saved, 210, 420) : 0);
    }

    private void CaptureLayout(MainViewModel vm)
    {
        static double Ratio(GridLength a, GridLength b) => a.Value / Math.Max(.001, a.Value + b.Value);
        var state = vm.Layout;
        state.Navigation = _navigation;
        if (_navigation) state.Saved = SavedWidth.Width.Value;
        state.ExplorerShare = Ratio(ExplorerHeight.Height, LibraryHeight.Height);
        state.Classes = ClassWidth.Width.Value;
        state.Collections = Documents.CollectionWidth.Width.Value > 0 ? Documents.CollectionWidth.Width.Value : Documents.BrowserWidth;
        state.VariablesShare = Ratio(VariablesWidth.Width, StatementWidth.Width);
        state.Editor = Ratio(EditorHeight.Height, OutputHeight.Height);
        state.Schema = Ratio(ClassHeight.Height, DetailHeight.Height);
        state.Matches = Ratio(MatchHeight.Height, FindHeight.Height);
        state.Sample = Ratio(SampleWidth.Width, PreviewWidth.Width);
        state.Keys = Documents.KeyWidth.Width.Value;
        vm.SaveLayout();
    }

    private void RestoreLayout(MainViewModel vm)
    {
        static GridLength Star(double value) => new(Math.Clamp(value, .05, .95), GridUnitType.Star);
        var state = vm.Layout;
        _navigation = false;
        SetNavigation(vm.ExplorerVisible, state);
        ExplorerHeight.Height = Star(state.ExplorerShare);
        LibraryHeight.Height = Star(1 - state.ExplorerShare);
        ClassWidth.Width = new GridLength(Math.Clamp(state.Classes, 180, 250));
        Documents.SetBrowser(false);
        Documents.BrowserWidth = state.Collections;
        VariablesWidth.Width = Star(state.VariablesShare);
        StatementWidth.Width = Star(1 - state.VariablesShare);
        EditorHeight.Height = Star(state.Editor);
        OutputHeight.Height = Star(1 - state.Editor);
        ClassHeight.Height = Star(state.Schema);
        DetailHeight.Height = Star(1 - state.Schema);
        MatchHeight.Height = Star(state.Matches);
        FindHeight.Height = Star(1 - state.Matches);
        SampleWidth.Width = Star(state.Sample);
        PreviewWidth.Width = Star(1 - state.Sample);
        Documents.KeyWidth.Width = new GridLength(Math.Clamp(state.Keys, 100, 440));
    }
}
