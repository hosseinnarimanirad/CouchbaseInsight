using System.Text.Json;
using System.Text.RegularExpressions;

namespace CouchbaseInsight.Services;

public sealed record LiteralSuggestion(int Offset, string Literal, string Json, string Name, int? Count)
{
    public string Label => Count is int n ? $"List · {n} items · {Preview}" : Preview;
    private string Preview => Json.Length > 36 ? Json[..36] + "…" : Json;
}

/// <summary>Recognize named SQL++ parameters and propose only literal replacements.</summary>
public static partial class QueryParameters
{
    // Consume quoted text and comments before matching names and brackets.
    internal const string QuotedOrComment = """--[^\r\n]*|/\*[\s\S]*?(?:\*/|\z)|'(?:\\[\s\S]|''|[^'\\])*(?:'|\z)|"(?:\\[\s\S]|""|[^"\\])*(?:"|\z)|\x60(?:\x60\x60|[^\x60])*(?:\x60|\z)""";

    [GeneratedRegex(QuotedOrComment + """|(?<![\w$])\$(?:[a-z_]\w*)?|[\[\]]|(?<![\w.$])(?:true|false|null|-?\d+(?:\.\d+)?(?:e[+-]?\d+)?)(?![\w.])""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Tokens();

    [GeneratedRegex(@"^[a-zA-Z_][a-zA-Z_0-9]*\z")]
    public static partial Regex NamePattern();

    [GeneratedRegex(@"(?i)^\s+AS\s+([a-z_][a-z_0-9]*)\b")]
    private static partial Regex Alias();

    [GeneratedRegex(@"(?i)([a-z_][a-z_0-9]*)\s*(?:!=|<>|>=|<=|=|<|>|\bIN)\s*$")]
    private static partial Regex ComparedField();

    public static Dictionary<string, JsonElement> Parse(string text)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text)) return values;
        using var doc = JsonDocument.Parse(text);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new FormatException("Enter a JSON object with a key for each variable.");
        foreach (var item in doc.RootElement.EnumerateObject())
        {
            var name = item.Name.StartsWith('$') ? item.Name[1..] : item.Name;
            if (!NamePattern().IsMatch(name)) throw new FormatException("Use letters, digits and _ in variable names. Start with a letter or _.");
            if (!values.TryAdd(name, item.Value.Clone())) throw new FormatException($"Duplicate variable: ${name}");
        }
        return values;
    }

    // Use the same SQL++ lexer as execution so quoted names and comments stay literal.
    public static bool IsParameterStart(string sql, int offset)
    {
        if ((uint)offset >= sql.Length || sql[offset] != '$') return false;
        foreach (var token in Tokens().EnumerateMatches(sql))
        {
            if (token.Index >= offset) return token.Index == offset;
            if (token.Index + token.Length > offset) return false;
        }
        return false;
    }

    public static IEnumerable<(int Offset, string Name)> References(string sql)
    {
        foreach (Match token in Tokens().Matches(sql))
            if (token.Length > 1 && sql[token.Index] == '$')
                yield return (token.Index, token.Value[1..]);
    }

    public static Dictionary<string, JsonElement> Bind(string sql, string text)
    {
        var values = Parse(text);
        var used = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (_, name) in References(sql))
        {
            if (!values.TryGetValue(name, out var value)) throw new FormatException($"Enter a value for ${name}.");
            used[name] = value;
        }
        return used;
    }

    public static IReadOnlyList<LiteralSuggestion> Suggest(string sql)
    {
        var items = new List<LiteralSuggestion>();
        int depth = 0, start = 0;
        foreach (Match token in Tokens().Matches(sql))
        {
            var value = token.Value;
            if (value == "[")
            {
                if (depth++ == 0) start = token.Index;
                continue;
            }
            if (value == "]")
            {
                if (depth == 0 || --depth != 0) continue;
                // A subscript such as users[0] isn't a literal list.
                if (start > 0 && (char.IsLetterOrDigit(sql[start - 1]) || sql[start - 1] is '_' or ']' or ')')) continue;
                value = sql[start..(token.Index + 1)];
            }
            else
            {
                if (depth != 0 || value[0] is '$' or '\x60' or '/' || value.StartsWith("--")) continue;
                start = token.Index;
            }
            var json = value;
            if (value[0] == '[' && value.Contains('\''))
            {
                json = Tokens().Replace(value, match =>
                {
                    var v = match.Value;
                    if (v[0] != '\'' || v.Length < 2 || v[^1] != '\'' || v.Contains('\\')) return v;
                    return JsonSerializer.Serialize(v[1..^1].Replace("''", "'"));
                });
            }
            else if (value[0] == '\'')
            {
                if (value.Length < 2 || value[^1] != '\'' || value.Contains('\\')) continue;
                json = JsonSerializer.Serialize(value[1..^1].Replace("''", "'"));
            }
            else if (char.IsLetter(value[0])) json = value.ToLowerInvariant();
            JsonElement literal;
            try { literal = JsonElement.Parse(json); }
            catch (JsonException) { continue; }
            var end = start + value.Length;
            var tail = sql.Substring(end, Math.Min(96, sql.Length - end));
            if (tail.TrimStart().StartsWith(':')) continue;
            var before = sql[Math.Max(0, start - 96)..start];
            var name = literal.ValueKind == JsonValueKind.Array ? Alias().Match(tail).Groups[1].Value : "";
            if (name.Length == 0) name = ComparedField().Match(before).Groups[1].Value;
            int? count = literal.ValueKind == JsonValueKind.Array ? literal.GetArrayLength() : null;
            if (name.Length == 0) name = count == null ? "value" : "items";
            if (count != null && !name.EndsWith('s')) name += "s";
            items.Add(new(start, value, JsonSerializer.Serialize(literal), name, count));
        }
        return items.OrderByDescending(x => x.Count.HasValue).ToArray();
    }
}
