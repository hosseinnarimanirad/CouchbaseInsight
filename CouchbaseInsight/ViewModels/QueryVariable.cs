using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CouchbaseInsight.Services;

namespace CouchbaseInsight.ViewModels;

public sealed partial class QueryVariable : ObservableObject
{
    private readonly Action _changed;
    private readonly Action<QueryVariable> _renamed;
    internal string ReferenceName { get; set; }
    internal string? NameError { get; set; }
    [ObservableProperty] private string _name;
    [ObservableProperty] private string _json;
    [ObservableProperty] private bool _active;
    [ObservableProperty] private string _kind = "";

    public QueryVariable(string name, JsonElement value, Action changed, Action<QueryVariable> renamed)
    {
        _changed = changed;
        _renamed = renamed;
        ReferenceName = _name = name;
        _json = JsonSerializer.Serialize(value, JsonText.Readable);
        Describe(value);
    }

    public string Label => "$" + Name;
    public string? Error { get; private set; }

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(Label));
        _renamed(this);
    }

    partial void OnJsonChanged(string value)
    {
        try { Describe(JsonElement.Parse(value)); }
        catch (JsonException ex)
        {
            Kind = "Invalid";
            Error = $"Invalid JSON at line {ex.LineNumber + 1}, position {ex.BytePositionInLine + 1}.";
        }
        _changed();
    }

    private void Describe(JsonElement value)
    {
        Error = null;
        Kind = value.ValueKind switch
        {
            JsonValueKind.Array => $"List · {value.GetArrayLength()}",
            JsonValueKind.True or JsonValueKind.False => "Boolean",
            _ => value.ValueKind.ToString()
        };
    }
}
