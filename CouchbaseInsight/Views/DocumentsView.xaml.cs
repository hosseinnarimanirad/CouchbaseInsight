using System.Windows;
using System.Windows.Controls;
using CouchbaseInsight.Models;

namespace CouchbaseInsight.Views;

public partial class DocumentsView : UserControl
{
    public static readonly DependencyProperty FieldsProperty = DependencyProperty.Register(
        nameof(Fields), typeof(IReadOnlyList<string>), typeof(DocumentsView),
        new PropertyMetadata(null, OnColumnsChanged));

    public static readonly DependencyProperty HasBodyColumnProperty = DependencyProperty.Register(
        nameof(HasBodyColumn), typeof(bool), typeof(DocumentsView),
        new PropertyMetadata(false, OnColumnsChanged));

    private void Collection_Menu(object sender, ContextMenuEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: DocumentCollection c } item &&
            Window.GetWindow(this) is MainWindow window)
            window.ShowPathMenu(item, new ViewModels.CatalogResult("Live", c.Bucket, c.Scope, c.Name) { Live = true }, e);
    }

    internal double BrowserWidth { get; set; } = 230;

    internal void SetBrowser(bool visible)
    {
        if (!visible && CollectionWidth.Width.Value > 0) BrowserWidth = CollectionWidth.Width.Value;
        CollectionPanel.Visibility = CollectionSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        CollectionWidth.MinWidth = visible ? 180 : 0;
        CollectionWidth.Width = new GridLength(visible ? Math.Clamp(BrowserWidth, 180, 320) : 0);
    }

    private void ToggleCollections(object sender, RoutedEventArgs e)
    {
        var open = CollectionPanel.Visibility != Visibility.Visible;
        if (open && ActualWidth < 850 && DataContext is ViewModels.MainViewModel vm)
            vm.Shell.ExplorerVisible = false;
        SetBrowser(open);
    }

    public DocumentsView() => InitializeComponent();

    public IReadOnlyList<string>? Fields
    {
        get => (IReadOnlyList<string>?)GetValue(FieldsProperty);
        set => SetValue(FieldsProperty, value);
    }

    public bool HasBodyColumn
    {
        get => (bool)GetValue(HasBodyColumnProperty);
        set => SetValue(HasBodyColumnProperty, value);
    }

    private static void OnColumnsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var view = (DocumentsView)sender;
        var table = view.DocumentTable;
        while (table.Columns.Count > 1) table.Columns.RemoveAt(table.Columns.Count - 1);
        if (view.HasBodyColumn) table.Columns.Add(JsonColumn("Body", null));
        foreach (var field in view.Fields ?? [])
            table.Columns.Add(JsonColumn(field.Length == 0 ? "\"\"" : field, field));
    }

    private static DataGridTextColumn JsonColumn(string header, string? field) =>
        JsonColumns.Create(header, field, nameof(DocumentRow.Document));
}
