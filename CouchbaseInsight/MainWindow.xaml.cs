using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using CouchbaseInsight.Services;
using CouchbaseInsight.Themes;
using CouchbaseInsight.ViewModels;

namespace CouchbaseInsight;

public partial class MainWindow : Window
{
    // Guards against the two-way password sync below echoing back on itself.
    private bool _syncingPassword;
    private readonly HashSet<Guid> _catalogPromptedProjects = new();

    // True when DWM draws the window edge itself (Windows 11); false means WPF draws it.
    private bool _nativeEdge;

    internal MainWindow(ProjectStore projects, Func<WorkspaceProject, MainViewModel> createWorkspace)
    {
        _projects = projects;
        _createWorkspace = createWorkspace;
        InitializeComponent();
        DataContextChanged += OnViewModelChanged;
        DataContext = _createWorkspace(_projects.ActiveProject);
        RefreshProjectPicker();
        ProjectPicker.SelectionChanged += ProjectPicker_OnSelectionChanged;
        Loaded += OnLoaded;
        StateChanged += (_, _) => UpdateChrome();
        ThemeManager.ThemeChanged += OnThemeChanged;
        Closed += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            if (DataContext is MainViewModel vm) vm.PropertyChanged -= OnViewModelPropertyChanged;
        };
    }

    private void OnThemeChanged(AppTheme _) => UpdateEdgeColour();

    // An open query with unsaved edits asks before the window goes, like switching to another one does.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_changingProject || (DataContext is MainViewModel vm && !vm.ConfirmClose()))
            e.Cancel = true;
        base.OnClosing(e);
        if (!e.Cancel && DataContext is MainViewModel current) CaptureLayout(current);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int round = DwmwcpRound;
        DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
        UpdateEdgeColour();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateChrome();
        UpdateThemeButton();

        if (_projects.LoadWarning is { } warning)
            ShowProjectError(warning);
    }

    private void OnViewModelChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MainViewModel previous) previous.PropertyChanged -= OnViewModelPropertyChanged;
        if (e.NewValue is MainViewModel current)
        {
            RestoreLayout(current);
            SetPasswordBox(current.Password);
            current.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    // VM -> PasswordBox: fired when switching saved connections sets Password programmatically.
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ExplorerVisible) && sender is MainViewModel workspace)
            SetNavigation(workspace.ExplorerVisible, workspace.Layout);
        else if (e.PropertyName == nameof(MainViewModel.Password) && DataContext is MainViewModel vm)
            SetPasswordBox(vm.Password);
        else if (e.PropertyName == nameof(MainViewModel.IsBusy) && ProjectCatalogTab.IsSelected)
            Dispatcher.InvokeAsync(OfferProjectCatalogAsync);
    }

    private async void WorkspaceTabs_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && ProjectCatalogTab?.IsSelected == true)
            await OfferProjectCatalogAsync();
    }

    private void QueryTable_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F || Keyboard.Modifiers != ModifierKeys.Control ||
            DataContext is not MainViewModel vm) return;

        e.Handled = true;
        vm.ShowQueryTable = false;
        Dispatcher.InvokeAsync(() =>
        {
            QueryResultEditor.Focus();
            ApplicationCommands.Find.Execute(null, QueryResultEditor.TextArea);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void FindById_OnClick(object sender, RoutedEventArgs e)
    {
        FindByIdTab.IsSelected = true;
        Dispatcher.InvokeAsync(() => ProjectDocumentKeyBox.Focus());
    }

    private void CatalogTree_OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is MainViewModel vm)
            vm.SelectedCatalogResult = e.NewValue as CatalogResult;
    }

    private async Task OfferProjectCatalogAsync()
    {
        if (!IsLoaded || !ProjectCatalogTab.IsSelected ||
            DataContext is not MainViewModel { IsBusy: false, HasProjectCatalog: false } vm ||
            !vm.RefreshCatalogCommand.CanExecute(null))
            return;

        var project = _projects.ActiveProject;
        if (!_catalogPromptedProjects.Add(project.Id)) return;

        var answer = MessageBox.Show(this,
            $"Connect to all {vm.SavedConnections.Count} saved connections in '{project.Name}' and load their schemas?",
            "Build project catalog", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes)
            await vm.RefreshCatalogCommand.ExecuteAsync(null);
    }

    // PasswordBox -> VM: push user-typed password into the ViewModel.
    private void PasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPassword) return;
        if (DataContext is MainViewModel vm && sender is PasswordBox box)
            vm.Password = box.Password;
    }

    private void SetPasswordBox(string password)
    {
        if (PasswordBox.Password == password) return;
        _syncingPassword = true;
        try { PasswordBox.Password = password; }
        finally { _syncingPassword = false; }
    }

    // ---- Window chrome ----
    //
    // The window draws its own caption, so the three buttons on the right and the maximised-state
    // inset are this class's job rather than the shell's.

    private void Minimise_OnClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void MaximiseRestore_OnClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// A WindowChrome window maximises to the monitor's full rectangle, which puts the outer few
    /// pixels of the content — the resize border's worth — off the edge of the screen. The inset
    /// gives them back, and the button glyph follows the state.
    /// </summary>
    private void UpdateChrome()
    {
        var maximised = WindowState == WindowState.Maximized;

        // Restored: a 1px edge of our own, unless DWM already draws one.
        BorderThickness = maximised
            ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 1)
            : new Thickness(_nativeEdge ? 0 : 1);
        SetResourceReference(BorderBrushProperty, maximised ? "Brush.Window" : "Brush.WindowEdge");

        MaximiseButton.Content = maximised ? "" : "";
        MaximiseButton.ToolTip = maximised ? "Restore" : "Maximise";
    }

    /// <summary>
    /// Paints the window edge in the theme's Brush.WindowEdge. Windows 11 takes it as the DWM
    /// border colour, which follows the rounded corners; older Windows rejects the attribute, and
    /// the window's own BorderBrush draws a square 1px edge instead. When maximised the brush is
    /// set to the window background, so the inset in UpdateChrome stays invisible.
    /// </summary>
    private void UpdateEdgeColour()
    {
        var edge = (TryFindResource("Brush.WindowEdge") as SolidColorBrush)?.Color ?? Colors.Gray;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            int colorRef = edge.R | (edge.G << 8) | (edge.B << 16);
            _nativeEdge = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref colorRef, sizeof(int)) == 0;
        }

        UpdateChrome();
    }

    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void ThemeButton_OnClick(object sender, RoutedEventArgs e)
    {
        ThemeManager.Toggle();
        UpdateThemeButton();
    }

    // The glyph names the theme you would switch to, not the one you are in: a sun on a dark
    // window, a moon on a light one.
    private void UpdateThemeButton()
    {
        var dark = ThemeManager.Current == AppTheme.Dark;
        ThemeButton.Content = dark ? "" : "";
        ThemeButton.ToolTip = dark ? "Switch to the light theme" : "Switch to the dark theme";
    }
}
