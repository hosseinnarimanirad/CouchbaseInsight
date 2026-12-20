using System.Collections;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CouchbaseInsight.Views;

public sealed class QueryTable : DataGrid
{
    protected override void OnItemsSourceChanged(IEnumerable oldValue, IEnumerable newValue)
    {
        Columns.Clear();
        base.OnItemsSourceChanged(oldValue, newValue);
        if (newValue is not IReadOnlyList<JsonElement> rows || rows.Count == 0) return;

        // Field names are literal JSON keys, never WPF property paths.
        var fields = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool hasValues = false;
        foreach (var row in rows)
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                hasValues = true;
                continue;
            }

            foreach (var property in row.EnumerateObject())
            {
                fields.TryAdd(property.Name, property.Value.ValueKind == JsonValueKind.Number);
                // Dynamic keys can otherwise create thousands of WPF columns.
                if (fields.Count > 128)
                {
                    Columns.Add(JsonColumns.Create("Full row (wide result)", null, ".", fullRow: true));
                    Columns[0].Width = new DataGridLength(1, DataGridLengthUnitType.Star);
                    return;
                }
            }
        }

        if (hasValues || fields.Count == 0)
            Columns.Add(JsonColumns.Create("Value", null, ".", fullRow: fields.Count == 0));
        foreach (var (field, numeric) in fields)
        {
            var column = JsonColumns.Create(field.Length == 0 ? "\"\"" : field, field, ".");
            column.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            column.MinWidth = Math.Clamp(field.Length * 8 + 36, 112, 260);
            if (numeric)
            {
                var style = new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
                column.ElementStyle = style;
                var header = new Style(typeof(DataGridColumnHeader),
                    (Style)FindResource(typeof(DataGridColumnHeader)));
                header.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
                column.HeaderStyle = header;
            }
            else if (field.Equals("id", StringComparison.OrdinalIgnoreCase) ||
                     field.EndsWith("_id", StringComparison.OrdinalIgnoreCase))
            {
                column.ElementStyle = (Style)FindResource("Text.DocumentKey");
            }
            Columns.Add(column);
        }
    }
}
