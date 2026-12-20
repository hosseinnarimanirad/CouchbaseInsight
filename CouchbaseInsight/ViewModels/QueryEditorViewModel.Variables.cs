using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CouchbaseInsight.Services;

namespace CouchbaseInsight.ViewModels;

public partial class QueryEditorViewModel
{
    [ObservableProperty] private string _variables = "";
    [ObservableProperty] private bool _variablesVisible;
    [ObservableProperty] private string _variableError = "";
    [ObservableProperty] private IReadOnlyList<LiteralSuggestion> _suggestions = [];
    [ObservableProperty] private LiteralSuggestion? _suggestion;
    [ObservableProperty] private string _variableName = "";

    public void LoadVariables(string json)
    {
        Variables = json;
        VariablesVisible = !string.IsNullOrWhiteSpace(json);
        Suggestion = Suggestions.FirstOrDefault();
        ChooseName();
    }

    partial void OnStatementChanged(string value)
    {
        VariableError = "";
        Suggestions = QueryParameters.Suggest(value);
        Suggestion = Suggestions.FirstOrDefault();
    }

    partial void OnSuggestionChanged(LiteralSuggestion? value) => ChooseName();

    private void ChooseName()
    {
        if (Suggestion == null) return;
        var name = Suggestion.Name;
        var candidate = name;
        for (int i = 2; Statement.Contains("$" + candidate, StringComparison.Ordinal) ||
             Variables.Contains("\"" + candidate + "\"", StringComparison.Ordinal); i++)
            candidate = name + i;
        VariableName = candidate;
    }

    public ObservableCollection<QueryVariable> VariableItems { get; } = [];
    [ObservableProperty] private QueryVariable? _selectedVariable;
    [ObservableProperty] private bool _rawVariables;
    [ObservableProperty] private string _entryError = "";
    private bool _editingItem;

    partial void OnSelectedVariableChanged(QueryVariable? oldValue, QueryVariable? newValue)
    {
        if (oldValue != null) oldValue.Active = false;
        if (newValue != null) newValue.Active = true;
        EntryError = newValue?.NameError ?? newValue?.Error ?? "";
    }

    partial void OnVariablesChanged(string value)
    {
        VariableError = "";
        if (!_editingItem) ReadItems(rawEdit: RawVariables);
    }

    partial void OnRawVariablesChanged(bool value)
    {
        if (!value) ReadItems();
    }

    private void ReadItems(bool rawEdit = false)
    {
        Dictionary<string, JsonElement> parsed;
        try { parsed = QueryParameters.Parse(Variables); }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            if (rawEdit) return; // A key or value is still being typed.
            RawVariables = true;
            Fail(ex);
            return;
        }

        // In the whole-object editor, only infer a rename for one changed key
        // with every value unchanged. Bulk replacements are not renames.
        if (rawEdit && parsed.Count == VariableItems.Count && VariableItems.All(v => v.Error == null && v.NameError == null))
        {
            var removed = VariableItems.Where(v => !parsed.ContainsKey(v.Name)).ToArray();
            if (removed.Length == 1)
            {
                var added = parsed.Keys.Except(VariableItems.Select(v => v.Name)).Single();
                if (VariableItems.All(v => JsonElement.DeepEquals(JsonElement.Parse(v.Json),
                    parsed[v == removed[0] ? added : v.Name])))
                {
                    _renamingRawKey = true;
                    try { removed[0].Name = added; }
                    finally { _renamingRawKey = false; }
                }
            }
        }

        // Reuse unchanged entries so extracting another value keeps the previous editor intact.
        var previous = SelectedVariable;
        foreach (var item in VariableItems.ToArray())
        {
            if (parsed.TryGetValue(item.Name, out var value) && item.Error == null && item.NameError == null &&
                JsonElement.DeepEquals(JsonElement.Parse(item.Json), value))
                parsed.Remove(item.Name);
            else VariableItems.Remove(item);
        }

        foreach (var (name, value) in parsed)
            VariableItems.Add(new QueryVariable(name, value, WriteItems, RenameVariable));

        SelectedVariable = previous != null && VariableItems.Contains(previous)
            ? previous : VariableItems.FirstOrDefault();
        VariableError = "";
    }

    private bool _renamingRawKey;
    internal event Action<QueryVariable, string, int[]>? ReferencesRenamed;

    private void RenameVariable(QueryVariable item)
    {
        var before = item.ReferenceName;
        var after = item.Name;
        item.NameError = !QueryParameters.NamePattern().IsMatch(after) ? "Use a name like phones or user_id."
            : VariableItems.Any(v => v != item && v.ReferenceName == after) ? $"Duplicate variable: {item.Label}" : null;
        if (item.NameError == null && before != after)
        {
            var references = QueryParameters.References(Statement).ToArray();
            var offsets = references.Where(r => r.Name == before).Select(r => r.Offset + 1).Reverse().ToArray();
            if (offsets.Length > 0 && references.Any(r => r.Name == after))
            {
                item.NameError = $"{item.Label} is already referenced in this query.";
                if (!_renamingRawKey) WriteItems();
                return;
            }
            item.ReferenceName = after;
            if (offsets.Length > 0)
            {
                if (ReferencesRenamed != null) ReferencesRenamed(item, before, offsets);
                else
                {
                    var sql = new System.Text.StringBuilder(Statement);
                    foreach (var offset in offsets) sql.Remove(offset, before.Length).Insert(offset, after);
                    Statement = sql.ToString();
                }
            }
        }
        if (!_renamingRawKey) WriteItems();
    }

    internal void RestoreVariableName(QueryVariable item, string expected, string name)
    {
        if (!VariableItems.Contains(item) || item.Name != expected ||
            VariableItems.Any(v => v != item && v.ReferenceName == name)) return;
        // The document's undo group handles the text replacements.
        item.ReferenceName = name;
        item.Name = name;
    }

    private void WriteItems()
    {
        _editingItem = true;
        try
        {
            Variables = VariableItems.Count == 0 ? "" : "{\n" + string.Join(",\n", VariableItems.Select(
                v => "  " + JsonSerializer.Serialize(v.Name) + ": " + v.Json.Replace("\n", "\n  "))) + "\n}";
            EntryError = SelectedVariable?.NameError ?? SelectedVariable?.Error ?? "";
        }
        finally { _editingItem = false; }
    }

    [RelayCommand]
    private void AddVariable()
    {
        var name = "value";
        for (int i = 2; VariableItems.Any(v => v.Name == name); i++) name = "value" + i;
        var item = new QueryVariable(name, JsonElement.Parse("null"), WriteItems, RenameVariable);
        VariableItems.Add(item);
        SelectedVariable = item;
        WriteItems();
    }

    [RelayCommand]
    private void RemoveVariable()
    {
        if (SelectedVariable is not { } item) return;
        int index = VariableItems.IndexOf(item);
        VariableItems.Remove(item);
        SelectedVariable = VariableItems.Count == 0 ? null : VariableItems[Math.Min(index, VariableItems.Count - 1)];
        WriteItems();
    }

    public void ShowVariable(string name)
    {
        var item = VariableItems.FirstOrDefault(v => v.ReferenceName == name);
        if (item == null) return;
        RawVariables = false;
        if (RawVariables) return;
        SelectedVariable = item;
        VariablesVisible = true;
    }

    internal bool CheckItems()
    {
        if (RawVariables) return true;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in VariableItems)
        {
            var error = item.NameError ?? (!names.Add(item.Name) ? $"Duplicate variable: {item.Label}" : item.Error);
            if (error == null) continue;
            SelectedVariable = item;
            VariablesVisible = true;
            VariableError = EntryError == "" ? error : "";
            return false;
        }
        return true;
    }

    public bool TryBindVariables(out Dictionary<string, JsonElement> parameters)
    {
        parameters = [];
        if (!CheckItems()) return false;
        try
        {
            parameters = QueryParameters.Bind(Statement, Variables);
            VariableError = "";
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return Fail(ex);
        }
    }

    public bool TryExtract(out string name, out string json)
    {
        name = VariableName.Trim().TrimStart('$');
        json = Variables;
        if (!CheckItems()) return false;
        if (Suggestion is not { } item || item.Offset > Statement.Length || !Statement.AsSpan(item.Offset).StartsWith(item.Literal)) return false;
        try
        {
            if (!QueryParameters.NamePattern().IsMatch(name)) throw new FormatException("Use a name like phones or user_id.");
            var values = QueryParameters.Parse(Variables);
            if (values.ContainsKey(name) || Statement.Contains("$" + name, StringComparison.Ordinal))
                throw new FormatException("Choose a variable name that is not already in use.");
            values.Add(name, JsonElement.Parse(item.Json));
            json = JsonSerializer.Serialize(values, JsonText.Readable);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return Fail(ex);
        }
    }

    private bool Fail(Exception ex)
    {
        VariablesVisible = true;
        VariableError = ex is JsonException error
            ? $"Invalid JSON at line {error.LineNumber + 1}, position {error.BytePositionInLine + 1}."
            : ex.Message;
        return false;
    }
}
