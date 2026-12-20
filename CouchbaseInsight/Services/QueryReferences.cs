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
        public readonly HashSet<string> Used = [];
        public Scope? Parent => parent;

        public Scope Resolve(string name) =>
            Aliases.Contains(name) || parent == null ? this : parent.Resolve(name);
    }

    internal readonly record struct Span(int Offset, int Length);
    internal sealed class Group(string name, HashSet<string> used)
    {
        public string Name => name;
        public List<Span> Positions { get; } = [];
        public int Definitions { get; set; }
        public bool IsTaken(string candidate) => used.Contains(candidate) || Conflicts.Contains(candidate);
        public HashSet<string> Conflicts { get; } = [];
    }

    private readonly Dictionary<int, Group> _byStart = [];
    private readonly string _sql;

    public QueryReferences(string sql)
    {
        _sql = sql;
        var names = new List<(Scope Scope, string Name, Span Position, bool Definition)>();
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
                bool definition = previous.Equals("AS", StringComparison.OrdinalIgnoreCase);
                if (definition) scope.Aliases.Add(name);
                // FROM p AS p names a keyspace first. In a correlated FROM p.items,
                // bind the source before the inner query declares its own aliases.
                bool source = previous.Equals("FROM", StringComparison.OrdinalIgnoreCase) ||
                              previous.Equals("JOIN", StringComparison.OrdinalIgnoreCase);
                var context = source ? scope.Resolve(name) : scope;
                if (source && !context.Aliases.Contains(name)) context = scope;
                var tail = sql.AsSpan(token.Index + token.Length).TrimStart();
                if (definition || (!tail.StartsWith("(") &&
                    (!source || tail.StartsWith(".") || context.Aliases.Contains(name))))
                {
                    scope.Used.Add(name);
                    names.Add((context, name, new Span(token.Index, token.Length), definition));
                }
            }
            previous = value;
        }

        var groups = new Dictionary<(Scope, string), Group>();
        foreach (var (context, name, position, definition) in names)
        {
            var owner = context.Resolve(name);
            if (!owner.Aliases.Contains(name) && !name.StartsWith('$') &&
                !sql.AsSpan(position.Offset + position.Length).TrimStart().StartsWith(".")) continue;
            if (!groups.TryGetValue((owner, name), out var group))
                groups[(owner, name)] = group = new Group(name, owner.Used);
            group.Positions.Add(position);
            if (definition) group.Definitions++;
            // A correlated reference must not become bound to a closer alias after F2.
            for (var nested = context; nested != owner; nested = nested.Parent!)
                group.Conflicts.UnionWith(nested.Aliases);
            _byStart[position.Offset] = group;
        }
    }

    internal IReadOnlyList<Span> At(int offset, bool caret) =>
        Find(offset, caret) is { Positions.Count: > 1 } group ? group.Positions : [];

    internal Group? AliasAt(int offset) =>
        Find(offset, true) is { Definitions: 1 } group && !group.Name.StartsWith('$') ? group : null;

    private Group? Find(int offset, bool caret)
    {
        if (offset < 0 || offset > _sql.Length) return null;
        if (caret && offset > 0 && (offset == _sql.Length || !IsName(_sql[offset]))) offset--;
        if (offset >= _sql.Length || !IsName(_sql[offset])) return null;
        var start = offset;
        while (start > 0 && IsName(_sql[start - 1])) start--;
        return _byStart.GetValueOrDefault(start);

        static bool IsName(char c) => char.IsLetterOrDigit(c) || c is '_' or '$' or '`';
    }
}
