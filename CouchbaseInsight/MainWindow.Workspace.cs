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
        if (DataContext is not MainViewModel vm || sender is not ListBox { SelectedItem: QueryPage page } list ||
            !vm.Pages.Contains(page)) return;
        vm.ActivatePageCommand.Execute(page);
        list.ScrollIntoView(vm.ActivePage);
    }

    private void Workspace_Key(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.IsWriteConfirmVisible || vm.IsActivityVisible) return;
        var mods = Keyboard.Modifiers;
        if (e.Key == Key.Escape && vm.ExplorerVisible) vm.ExplorerVisible = false;
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.P) ShowPalette(vm);
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.E) vm.ToggleExplorerCommand.Execute(null);
        else if (mods == ModifierKeys.Control && e.Key == Key.B) ToggleNavigation(vm);
        else if (mods == ModifierKeys.Control && e.Key == Key.T) vm.NewQueryCommand.Execute(null);
        else if (mods == ModifierKeys.Control && e.Key == Key.W && vm.SelectedTabIndex == 0) vm.ClosePageCommand.Execute(null);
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
        if (DataContext is not MainViewModel vm || vm.IsBusy || !vm.CanChangePage) return;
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
            Add("Browse documents", ExplorerDestination.Documents);
        }
        Add("Open in Schema explorer", ExplorerDestination.Schema);
        menu.IsOpen = true;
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

    private void QueryMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.IsOpen = true;
    }

    private void Panels_Click(object sender, RoutedEventArgs e) => ToggleNavigation((MainViewModel)DataContext);
    private void History_Click(object sender, RoutedEventArgs e) => ShowHistory((MainViewModel)DataContext);
    private void Saved_Click(object sender, RoutedEventArgs e) => ((MainViewModel)DataContext).HistoryVisible = false;
    private void Palette_Click(object sender, RoutedEventArgs e) => ShowPalette((MainViewModel)DataContext);

    private void ShowHistory(MainViewModel vm)
    {
        vm.SelectedTabIndex = 0;
        vm.ExplorerVisible = false;
        vm.HistoryVisible = true;
        if (!_navigation) ToggleNavigation(vm);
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
            Command("New query tab", vm.NewQueryCommand, "Ctrl+T");
            Command("Close current query tab", vm.ClosePageCommand, "Ctrl+W");
            foreach (var page in vm.Pages)
                actions.Add(new("Switch tab  /  " + page.Title, () =>
                {
                    vm.SelectedTabIndex = 0;
                    vm.ActivatePageCommand.Execute(page);
                }));
        }
        Command("Save query", vm.SaveQueryCommand, "Ctrl+S");
        Command("Run current query", vm.RunQueryCommand, "F5");
        Command("Cancel query", vm.CancelQueryCommand);
        Command("Copy result JSON", vm.CopyQueryResultCommand);
        Command("Toggle connection form", vm.ToggleConnectionPanelCommand);
        Command("Options", vm.OpenOptionsCommand);
        Command("Refresh live collections", vm.LoadDocumentCollectionsCommand);
        Command("Refresh project catalog", vm.RefreshCatalogCommand);
        var palette = new CommandPalette(actions) { Owner = this };
        if (palette.ShowDialog() == true && DataContext == vm)
        {
            if (palette.Choice != explorer) vm.ExplorerVisible = false;
            palette.Choice?.Run();
        }
    }

    private void ToggleNavigation(MainViewModel vm)
    {
        if (vm.SelectedTabIndex > 2)
        {
            vm.ToggleExplorerCommand.Execute(null);
            return;
        }
        vm.ExplorerVisible = false;
        if (_navigation) RememberWidths(vm.Layout);
        SetNavigation(!_navigation, vm.Layout);
    }

    private void RememberWidths(WorkspaceLayout layout)
    {
        layout.Saved = SavedWidth.Width.Value;
        layout.Classes = ClassWidth.Width.Value;
        layout.Collections = Documents.CollectionWidth.Width.Value;
    }

    private void SetNavigation(bool visible, WorkspaceLayout layout)
    {
        _navigation = visible;
        void Set(ColumnDefinition col, FrameworkElement pane, FrameworkElement splitter, double size, double min)
        {
            pane.Visibility = splitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            col.MinWidth = visible ? min : 0;
            col.Width = new GridLength(visible ? Math.Clamp(size, min, 540) : 0);
        }
        Set(SavedWidth, QueryNavigator, SavedSplitter, layout.Saved, 200);
        Set(ClassWidth, ClassPanel, ClassSplitter, layout.Classes, 280);
        Set(Documents.CollectionWidth, Documents.CollectionPanel, Documents.CollectionSplitter, layout.Collections, 190);
    }

    private void CaptureLayout(MainViewModel vm)
    {
        static double Ratio(GridLength a, GridLength b) => a.Value / Math.Max(.001, a.Value + b.Value);
        var state = vm.Layout;
        state.Navigation = _navigation;
        if (_navigation) RememberWidths(state);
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
        SetNavigation(state.Navigation, state);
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
