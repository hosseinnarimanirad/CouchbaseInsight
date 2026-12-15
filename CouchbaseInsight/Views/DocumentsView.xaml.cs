using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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

    private static readonly JsonCellConverter CellConverter = new();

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

    private static DataGridTextColumn JsonColumn(string header, string? field) => new()
    {
        Header = header,
        Width = 165,
        MinWidth = 75,
        Binding = new Binding(nameof(DocumentRow.Document))
        {
            Mode = BindingMode.OneWay,
            Converter = CellConverter,
            ConverterParameter = field
        }
    };

    private sealed class JsonCellConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not JsonElement body) return "";
            if (parameter is string field)
                return body.ValueKind == JsonValueKind.Object && body.TryGetProperty(field, out var item)
                    ? item.GetRawText()
                    : "";

            return body.ValueKind switch
            {
                JsonValueKind.Object => "",
                JsonValueKind.Undefined => "(Binary document)",
                _ => body.GetRawText()
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
