using System.Globalization;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Data;

namespace CouchbaseInsight.Views;

internal static class JsonColumns
{
    private static readonly JsonCellConverter ConverterInstance = new();

    internal static DataGridTextColumn Create(string header, string? field, string path, bool fullRow = false) => new()
    {
        Header = header,
        Width = 165,
        MinWidth = 75,
        Binding = new Binding(path)
        {
            Mode = BindingMode.OneWay,
            Converter = ConverterInstance,
            ConverterParameter = fullRow ? true : field
        }
    };

    private sealed class JsonCellConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not JsonElement body) return "";
            if (parameter is true) return body.GetRawText();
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
