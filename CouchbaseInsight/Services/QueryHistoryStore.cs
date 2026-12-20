using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using CouchbaseInsight.ViewModels;

namespace CouchbaseInsight.Services;

// Keep each completed run separate so a new query never rewrites older result sets.
internal sealed class QueryHistoryStore(string projectDirectory)
{
    internal const int Limit = 30;
    private readonly string _directory = Path.Combine(projectDirectory, "history");
    private static readonly JsonSerializerOptions Options = new() { MaxDepth = 128 };

    private sealed record StoredRun(DateTime Started, string Target, string Statement, string Outcome,
        long Milliseconds, string Variables, HistoryTarget? Connection, QueryOutput? Output, Guid? SavedQueryId = null);

    private IEnumerable<string> Files() => Directory.Exists(_directory)
        ? Directory.EnumerateFiles(_directory, "*.run").OrderDescending(StringComparer.Ordinal)
        : [];

    internal static bool IsStorageError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException;

    internal List<HistoryEntry> Load(out int skipped)
    {
        skipped = 0;
        var entries = new List<HistoryEntry>();
        foreach (var path in Files().Take(Limit))
        {
            try
            {
                var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                var run = JsonSerializer.Deserialize<StoredRun>(bytes, Options) ?? throw new JsonException();
                // Session numbers restart with the application. A disk snapshot is always stale.
                entries.Add(new HistoryEntry(run.Started, run.Target, run.Statement, run.Outcome, run.Milliseconds)
                {
                    Variables = run.Variables,
                    Connection = run.Connection,
                    SavedQueryId = run.SavedQueryId,
                    Session = -1,
                    Output = run.Output is { } output ? output with { Session = -1 } : null
                });
            }
            catch (Exception ex) when (IsStorageError(ex)) { skipped++; }
        }
        return entries;
    }

    internal void Append(HistoryEntry entry)
    {
        var run = new StoredRun(entry.Started, entry.Target, entry.Statement, entry.Outcome,
            entry.Milliseconds, entry.Variables, entry.Connection, entry.Output, entry.SavedQueryId);
        var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(run, Options),
            null, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, $"{DateTime.UtcNow.Ticks:D19}-{entry.RunId:N}.run");
        var temp = path + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path);
        }
        finally { File.Delete(temp); }
        foreach (var old in Files().Skip(Limit)) File.Delete(old);
    }

    internal void Clear()
    {
        foreach (var path in Files()) File.Delete(path);
    }
}
