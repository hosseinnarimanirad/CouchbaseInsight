using System.Text.RegularExpressions;

namespace CouchbaseInsight.Services;

// Index identifier positions once per edit. Resolve names after scanning because SELECT
// expressions usually precede the FROM/JOIN aliases they reference.
internal sealed partial class QueryReferences
{
    [GeneratedRegex(QueryParameters.QuotedOrComment + @"|\$?\w+|\S")]
    private static partial Regex Tokens();

    private sealed class Scope(Scope? parent)
    {
        public readonly HashSet<string> Aliases = [];

        public Scope Resolve(string name) =>
            Aliases.Contains(name) || parent == null ? this : parent.Resolve(name);
    }

    internal readonly record struct Span(int Offset, int Length);
    private readonly Dictionary<int, List<Span>> _byStart = [];
    private readonly string _sql;

    public QueryReferences(string sql)
    {
        _sql = sql;
        var names = new List<(Scope Scope, string Name, Span Position)>();
        var scope = new Scope(null);
        var stack = new Stack<Scope>();
        var previous = "";
        foreach (Match token in Tokens().Matches(sql))
        {
            var value = token.Value;
            if (value.StartsWith("--") || value.StartsWith("/*")) continue;
            if (value == ";")
            {
                stack.Clear();
                scope = new Scope(null);
            }
            else if (value == "(") stack.Push(scope);
            else if (value == ")" && stack.TryPop(out var outer)) scope = outer;
            else if (previous == "(" && (value.Equals("SELECT", StringComparison.OrdinalIgnoreCase) ||
                                         value.Equals("WITH", StringComparison.OrdinalIgnoreCase)))
                scope = new Scope(scope);
            else if (previous != "." && (char.IsLetter(value[0]) || value[0] is '_' or '$' or '`'))
            {
                var name = value.Trim('`');
                if (previous.Equals("AS", StringComparison.OrdinalIgnoreCase)) scope.Aliases.Add(name);
                names.Add((scope, name, new Span(token.Index, token.Length)));
            }
            previous = value;
        }

        var groups = new Dictionary<(Scope, string), List<Span>>();
        foreach (var (context, name, position) in names)
        {
            var owner = context.Resolve(name);
            if (!owner.Aliases.Contains(name) && !name.StartsWith('$') &&
                !sql.AsSpan(position.Offset + position.Length).TrimStart().StartsWith(".")) continue;
            if (!groups.TryGetValue((owner, name), out var group))
                groups[(owner, name)] = group = [];
            group.Add(position);
            _byStart[position.Offset] = group;
        }
    }

    internal IReadOnlyList<Span> At(int offset, bool caret)
    {
        if (offset < 0 || offset > _sql.Length) return [];
        if (caret && offset > 0 && (offset == _sql.Length || !IsName(_sql[offset]))) offset--;
        if (offset >= _sql.Length || !IsName(_sql[offset])) return [];
        var start = offset;
        while (start > 0 && IsName(_sql[start - 1])) start--;
        if (!_byStart.TryGetValue(start, out var group) || group.Count < 2) return [];
        return group;

        static bool IsName(char c) => char.IsLetterOrDigit(c) || c is '_' or '$' or '`';
    }
}
