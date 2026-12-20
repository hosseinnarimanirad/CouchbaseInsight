using System.IO;
using System.Text.Json;

namespace CouchbaseInsight.Services;

// Project-local UI state. Never serialize editor contents, query results, credentials or write permissions.
internal sealed record PageBookmark(Guid? Id, int Caret);

internal sealed class WorkspaceLayout
{
    public List<PageBookmark> Pages { get; set; } = [];
    public bool Docked { get; set; }
    public int[]? Tools { get; set; }
    public double ExplorerShare { get; set; } = .56;
    public int Page { get; set; }
    public int Section { get; set; }
    public int Detail { get; set; }
    public bool Builder { get; set; }
    public bool Details { get; set; }
    public bool Inspector { get; set; } = true;
    public bool Navigation { get; set; } = true;
    public double Saved { get; set; } = 280;
    public double Classes { get; set; } = 235;
    public double Collections { get; set; } = 280;
    public double Keys { get; set; } = 205;
    public double VariablesShare { get; set; } = .3;
    public double Editor { get; set; } = .5;
    public double Schema { get; set; } = .67;
    public double Matches { get; set; } = .4;
    public double Sample { get; set; } = .4;

    internal static WorkspaceLayout Load(string? directory)
    {
        if (directory == null) return new();
        try
        {
            var path = Path.Combine(directory, "workspace.json");
            if (File.Exists(path) && JsonSerializer.Deserialize<WorkspaceLayout>(File.ReadAllText(path))
                is { Pages: not null } layout && layout.Pages.All(p => p != null)) return layout;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    internal void Save(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "workspace.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, true);
    }
}
