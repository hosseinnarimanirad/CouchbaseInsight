using System.IO;
using System.Text.Json;
using CouchbaseInsight.Models;

namespace CouchbaseInsight.Services;

/// <summary>
/// Persists connection profiles across two backends:
/// <list type="bullet">
///   <item>non-secret metadata (name, connection string, username, external flag) as JSON under
///   the project's connections.json;</item>
///   <item>each password in the Windows Credential Vault via <see cref="ICredentialStore"/>,
///   scoped to the project's ID and profile name. Default keeps its original credential keys.</item>
/// </list>
/// The split is hidden behind the <see cref="IConnectionStore"/> API.
/// </summary>
public class ConnectionStore : IConnectionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly ICredentialStore _credentials;
    private readonly string _filePath;
    private readonly string _credentialPrefix;

    public ConnectionStore(ICredentialStore credentials, string? projectDirectory = null, Guid projectId = default)
    {
        _credentials = credentials;
        _filePath = Path.Combine(projectDirectory ?? ProjectStore.AppDirectory, "connections.json");
        _credentialPrefix = projectId == Guid.Empty ? "CouchbaseInsight:" : $"CouchbaseInsightProject:{projectId:N}:";
    }

    // On-disk shape: metadata only — no secret ever touches this file.
    private sealed class StoredProfile
    {
        public string Name { get; set; } = string.Empty;
        public string ConnectionString { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public bool UseNetworkResolutionExternal { get; set; }
    }

    public List<ConnectionProfile> Load()
    {
        try { return ReadProfiles(_credentials.ReadSecret); }
        catch
        {
            // Corrupt or unreadable file: start clean rather than crashing the app.
            return new List<ConnectionProfile>();
        }
    }

    internal List<ConnectionProfile> LoadForExport() => ReadProfiles(_credentials.ReadSecretForExport);

    private List<ConnectionProfile> ReadProfiles(Func<string, string?> readSecret)
    {
        List<StoredProfile> stored;
        try
        {
            stored = JsonSerializer.Deserialize<List<StoredProfile>>(File.ReadAllText(_filePath), JsonOptions)
                     ?? throw new InvalidDataException("The saved connection list is empty or invalid.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }

        return stored.Select(profile => new ConnectionProfile
        {
            Name = profile.Name,
            ConnectionString = profile.ConnectionString,
            Username = profile.Username,
            Password = readSecret(TargetFor(profile.Name)) ?? string.Empty,
            UseNetworkResolutionExternal = profile.UseNetworkResolutionExternal
        }).ToList();
    }

    internal void DeleteCredentials(IEnumerable<ConnectionProfile> profiles)
    {
        foreach (var profile in profiles) _credentials.Delete(TargetFor(profile.Name));
    }

    internal void DeleteAllCredentials()
    {
        foreach (var target in _credentials.Enumerate(_credentialPrefix))
            _credentials.Delete(target);
    }

    public void Save(IEnumerable<ConnectionProfile> profiles)
    {
        var list = profiles.ToList();

        // 1. Write metadata JSON (no secrets).
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        var stored = list.Select(p => new StoredProfile
        {
            Name = p.Name,
            ConnectionString = p.ConnectionString,
            Username = p.Username,
            UseNetworkResolutionExternal = p.UseNetworkResolutionExternal
        }).ToList();
        File.WriteAllText(_filePath, JsonSerializer.Serialize(stored, JsonOptions));

        // 2. Store each password in the vault.
        var desiredTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in list)
        {
            var target = TargetFor(p.Name);
            desiredTargets.Add(target);
            _credentials.Write(target, p.Username, p.Password);
        }

        // 3. Reconcile: remove vault entries for profiles that no longer exist (deletes/renames).
        foreach (var target in _credentials.Enumerate(_credentialPrefix))
        {
            if (!desiredTargets.Contains(target))
                _credentials.Delete(target);
        }
    }

    private string TargetFor(string profileName) => _credentialPrefix + profileName;
}
