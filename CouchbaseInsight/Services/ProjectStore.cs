using System.IO;
using System.Text.Json;

namespace CouchbaseInsight.Services;

internal sealed record WorkspaceProject(Guid Id, string Name);

internal sealed class ProjectStore
{
    public const int MaxNameLength = 80;

    public static string AppDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CouchbaseInsight");

    private static readonly WorkspaceProject DefaultProject = new(Guid.Empty, "Default");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath;
    private Catalog _catalog = new(Guid.Empty, []);

    public ProjectStore(string? directory = null)
    {
        _filePath = Path.Combine(directory ?? AppDirectory, "projects.json");
        try { _catalog = Read(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Keep Default available. Updates re-read the file and surface the error rather than overwriting it.
            LoadWarning = $"Could not open the project list: {ex.Message}";
        }
    }

    public string? LoadWarning { get; }
    public IEnumerable<WorkspaceProject> Projects => new[] { DefaultProject }.Concat(_catalog.Projects);
    public WorkspaceProject ActiveProject => Projects.First(project => project.Id == _catalog.ActiveId);

    public static string DirectoryFor(WorkspaceProject project) => project.Id == Guid.Empty
        ? AppDirectory
        : Path.Combine(AppDirectory, "projects", project.Id.ToString("N"));

    public static string? NameError(string name, IEnumerable<WorkspaceProject> projects)
    {
        if (name.Length is 0 or > MaxNameLength)
            return $"Enter a project name of 1–{MaxNameLength} characters.";
        return projects.Any(project => string.Equals(project.Name, name, StringComparison.OrdinalIgnoreCase))
            ? $"A project named '{name}' already exists." : null;
    }

    public void CreateAndSelect(WorkspaceProject project) => Update(catalog =>
    {
        if (NameError(project.Name, new[] { DefaultProject }.Concat(catalog.Projects)) is { } error)
            throw new InvalidOperationException(error);
        return new Catalog(project.Id, [.. catalog.Projects, project]);
    });

    public void Select(Guid id) => Update(catalog =>
    {
        if (id != Guid.Empty && !catalog.Projects.Any(project => project.Id == id))
            throw new InvalidOperationException("The selected project could not be found.");
        return catalog with { ActiveId = id };
    });

    private Catalog Read()
    {
        try
        {
            using var stream = File.Open(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var catalog = JsonSerializer.Deserialize<Catalog>(stream, JsonOptions);
            if (catalog?.Projects is null || catalog.Projects.Any(project => project is null || project.Id == Guid.Empty ||
                    string.IsNullOrWhiteSpace(project.Name)) ||
                catalog.Projects.Select(project => project.Id).Distinct().Count() != catalog.Projects.Count)
                throw new JsonException("Invalid project list.");

            return catalog.ActiveId == Guid.Empty || catalog.Projects.Any(project => project.Id == catalog.ActiveId)
                ? catalog : catalog with { ActiveId = Guid.Empty };
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new Catalog(Guid.Empty, []);
        }
    }

    private void Update(Func<Catalog, Catalog> change)
    {
        using var mutex = new Mutex(false, @"Local\CouchbaseInsight.ProjectStore");
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2)))
                throw new IOException("Another window is updating the project list. Try again.");
        }
        catch (AbandonedMutexException) { }

        try
        {
            var next = change(Read());
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var temporary = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(next, JsonOptions));
                File.Move(temporary, _filePath, overwrite: true);
                _catalog = next;
            }
            finally { File.Delete(temporary); }
        }
        finally { mutex.ReleaseMutex(); }
    }

    private sealed record Catalog(Guid ActiveId, IReadOnlyList<WorkspaceProject> Projects);
}
