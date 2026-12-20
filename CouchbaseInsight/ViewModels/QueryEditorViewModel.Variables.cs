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

    partial void OnVariablesChanged(string value) => VariableError = "";

    public bool TryBindVariables(out Dictionary<string, JsonElement> parameters)
    {
        parameters = [];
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
