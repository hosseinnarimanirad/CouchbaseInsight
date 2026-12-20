using System.IO;
using System.Text;
using System.Text.Json;

namespace CouchbaseInsight.Services;

internal static class QueryResultExport
{
    public static void Save(string path, string format, string json, IReadOnlyList<JsonElement> rows)
    {
        // Finish the file before replacing a previous export.
        var temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(format == "csv")))
            {
                if (format == "csv") WriteCsv(writer, rows);
                else writer.Write(json);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static void WriteCsv(TextWriter writer, IReadOnlyList<JsonElement> rows)
    {
        // Keep first-seen column order, including fields that only appear in later rows.
        var fields = new Dictionary<string, int>(StringComparer.Ordinal);
        bool scalar = false;
        foreach (var row in rows)
        {
            if (row.ValueKind != JsonValueKind.Object) scalar = true;
            else foreach (var property in row.EnumerateObject())
                fields.TryAdd(property.Name, fields.Count);
        }

        var headers = fields.Keys.ToList();
        if (scalar || fields.Count == 0)
        {
            var label = "Value";
            for (var n = 2; fields.ContainsKey(label); n++) label = $"Value {n}";
            headers.Add(label);
        }
        WriteRow(writer, headers);

        var cells = new string?[headers.Count];
        foreach (var row in rows)
        {
            Array.Clear(cells);
            if (row.ValueKind != JsonValueKind.Object || fields.Count == 0)
                cells[^1] = Cell(row);
            else foreach (var property in row.EnumerateObject())
                cells[fields[property.Name]] = Cell(property.Value);
            WriteRow(writer, cells);
        }
    }

    private static string? Cell(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();

    private static void WriteRow(TextWriter writer, IReadOnlyList<string?> cells)
    {
        for (int i = 0; i < cells.Count; i++)
        {
            if (i > 0) writer.Write(',');
            if (cells[i] is not { } text) continue;
            if (text.AsSpan().IndexOfAny(",\"\r\n") < 0) writer.Write(text);
            else
            {
                writer.Write('"');
                writer.Write(text.Replace("\"", "\"\""));
                writer.Write('"');
            }
        }
        writer.Write("\r\n");
    }
}
