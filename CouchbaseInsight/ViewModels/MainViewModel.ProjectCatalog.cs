using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchbaseInsight.Models;
using CouchbaseInsight.Services;

namespace CouchbaseInsight.ViewModels;

public sealed record CatalogResult(
    string Connection, string? Bucket = null, string? Scope = null, string? Collection = null,
    string? Field = null, string? Types = null)
{
    public string Kind => Field is not null ? "Field" : Collection is not null ? "Collection" :
        Scope is not null ? "Scope" : Bucket is not null ? "Bucket" : "Connection";

    public string Path { get; } = string.Join(" / ", new[] { Connection, Bucket, Scope, Collection, Field }
        .OfType<string>());

    public string Name => Field ?? Collection ?? Scope ?? Bucket ?? Connection;
    public string? SchemaStatus { get; init; }
    public IReadOnlyList<CatalogResult> Children { get; init; } = [];
    public bool IsExpanded { get; set; }
}

public partial class MainViewModel
{
    private const int SchemaExplorerTab = 1;
    private readonly Dictionary<string, CatalogConnection> _catalog = new(StringComparer.OrdinalIgnoreCase);
    private ProjectSchemaCatalog _catalogStore = null!;
    private CatalogResult[] _catalogTree = [];
    private ConnectionSettings? _activeSettings;
    private Task _schemaScopesLoaded = Task.CompletedTask;

    [ObservableProperty] private string _catalogSearch = "";
    [ObservableProperty] private string _catalogSummary = "";
    [ObservableProperty] private string _catalogIssues = "";
    [ObservableProperty] private IReadOnlyList<CatalogResult> _catalogResults = [];
    [ObservableProperty] private bool _hasProjectCatalog;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCatalogResultCommand))]
    private CatalogResult? _selectedCatalogResult;

    private void InitProjectCatalog()
    {
        _catalogStore = new ProjectSchemaCatalog(_projectDirectory ?? ProjectStore.AppDirectory);
        try
        {
            foreach (var connection in _catalogStore.Load())
                _catalog[connection.Name] = connection;
            RebuildCatalogResults();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _catalog.Clear();
            RebuildCatalogResults();
            CatalogIssues = $"Could not read the saved catalog. {ExceptionReport.Summarize(ex)}";
        }
    }

    private void RebuildCatalogResults()
    {
        _catalogTree = SavedConnections.Select(profile =>
            BuildCatalogBranch(profile.Name, _catalog.GetValueOrDefault(profile.Name))).ToArray();
        var indexed = SavedConnections.Select(profile => _catalog.GetValueOrDefault(profile.Name))
            .OfType<CatalogConnection>().ToArray();
        var collections = indexed.SelectMany(connection => connection.Buckets)
            .SelectMany(bucket => bucket.Scopes).SelectMany(scope => scope.Collections).ToArray();
        var unavailable = collections.Count(collection => collection.SamplingUnavailable);
        var empty = collections.Count(collection => collection.IsEmpty);
        var saved = collections.Count(collection => collection.Fields is not null && !collection.IsEmpty);
        HasProjectCatalog = indexed.Length > 0;
        CatalogSummary = SavedConnections.Count == 0 ? "Save a connection to build this project's catalog." :
            indexed.Length == 0 ? "Refresh catalog to index this project's saved connections." :
            $"{indexed.Length} of {SavedConnections.Count} connections discovered · " +
            $"{saved} of {collections.Length} collections with saved schema · " +
            (empty > 0 ? $"{empty} empty · " : "") +
            (unavailable > 0 ? $"{unavailable} without a usable index or KV sampling · " : "") +
            $"Last refresh {indexed.Max(connection => connection.RefreshedAt).ToLocalTime():g}";
        FilterCatalog();
        RefreshCatalogCommand.NotifyCanExecuteChanged();
    }

    private static CatalogResult BuildCatalogBranch(string name, CatalogConnection? connection)
    {
        var buckets = new List<CatalogResult>();
        foreach (var bucket in connection?.Buckets ?? [])
        {
            var scopes = new List<CatalogResult>();
            foreach (var scope in bucket.Scopes)
            {
                var collections = scope.Collections.Select(collection =>
                    new CatalogResult(name, bucket.Name, scope.Name, collection.Name)
                    {
                        SchemaStatus = CollectionStatus(collection),
                        Children = (collection.Fields ?? []).Select(field => new CatalogResult(
                            name, bucket.Name, scope.Name, collection.Name, field.Name, field.Types)).ToArray()
                    }).ToArray();
                scopes.Add(new CatalogResult(name, bucket.Name, scope.Name)
                {
                    Children = collections
                });
            }
            buckets.Add(new CatalogResult(name, bucket.Name) { Children = scopes });
        }
        return new CatalogResult(name) { Children = buckets };
    }

    private static string? CollectionStatus(CatalogCollection collection)
    {
        if (collection.IsEmpty) return "Empty";
        if (collection.SamplingUnavailable)
            return collection.Fields is null ? "Names only · sampling unavailable" : "Cached fields · sampling unavailable";
        return collection.Fields is null ? "Names only" : null;
    }

    partial void OnCatalogSearchChanged(string value) => FilterCatalog();

    private void FilterCatalog()
    {
        var search = CatalogSearch.Trim();
        SelectedCatalogResult = null;
        CatalogResults = !HasProjectCatalog ? [] : search.Length == 0
            ? _catalogTree
            : FilterCatalogTree(_catalogTree, search, search.Contains('/'));
    }

    private static CatalogResult[] FilterCatalogTree(
        IReadOnlyList<CatalogResult> nodes, string search, bool matchPath)
    {
        var matches = new List<CatalogResult>();
        foreach (var node in nodes)
        {
            var children = FilterCatalogTree(node.Children, search, matchPath);
            var label = matchPath ? node.Path : node.Name;
            if (children.Length > 0)
                matches.Add(node with { Children = children, IsExpanded = true });
            else if (label.Contains(search, StringComparison.OrdinalIgnoreCase))
                matches.Add(node with { IsExpanded = false });
        }
        return matches.ToArray();
    }

    private bool CanRefreshCatalog() => !IsBusy && SavedConnections.Count > 0;

    [RelayCommand(CanExecute = nameof(CanRefreshCatalog))]
    private Task RefreshCatalogAsync() => RefreshCatalogAsync(static () => new CouchbaseService());

    internal Task RefreshCatalogAsync(Func<ICouchbaseService> createService) =>
        RunGuarded("Refreshing project catalog…", async ct =>
    {
        var failures = new List<string>();
        var profiles = SavedConnections.ToArray();
        var processed = 0;
        var updated = 0;
        ActivityPercent = 0;
        CatalogIssues = "";

        void ShowProgress(string detail) => SetActivity(
            $"{processed:N0} of {profiles.Length:N0} connections processed · {updated:N0} loaded" +
            $"{Environment.NewLine}{detail}");

        try
        {
            foreach (var profile in profiles)
            {
                ct.ThrowIfCancellationRequested();
                ShowProgress($"Connecting to {profile.Name}");
                try
                {
                    var snapshot = await ReadCatalogProfileAsync(createService, profile, _catalog.GetValueOrDefault(profile.Name),
                        ShowProgress, failures.Add, ct).WaitAsync(ct);
                    ct.ThrowIfCancellationRequested();
                    if (snapshot is not null)
                    {
                        _catalog[profile.Name] = snapshot;
                        updated++;
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    failures.Add($"{profile.Name}: {ExceptionReport.Summarize(ex)}");
                }
                processed++;
                ActivityPercent = processed * 100.0 / profiles.Length;
            }
        }
        finally
        {
            ShowProgress(ct.IsCancellationRequested ? "Saving completed connections…" : "Saving catalog…");
            try
            {
                if (updated > 0) SaveCatalog();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add($"Could not save the catalog. {ExceptionReport.Summarize(ex)}");
            }
            RebuildCatalogResults();
            CatalogIssues = string.Join(Environment.NewLine, failures);
        }

        ct.ThrowIfCancellationRequested();
        Report(failures.Count == 0 ? $"Refreshed {updated} connection(s)." :
            $"Refreshed with {failures.Count} issue(s). See Project catalog for details.",
            failures.Count == 0 ? StatusKind.Ok : StatusKind.Error);
    }, cancellable: true, showImmediately: true);

    // The SDK can still be opening a cluster or bucket after the user cancels. This task owns
    // that connection until it can dispose it. The refresh can return immediately via WaitAsync.
    private static async Task<CatalogConnection?> ReadCatalogProfileAsync(
        Func<ICouchbaseService> createService, ConnectionProfile profile, CatalogConnection? previous, Action<string> progress,
        Action<string> reportFailure, CancellationToken ct)
    {
        try
        {
            await using var service = createService();
            return await ProjectSchemaCatalog.ReadConnectionAsync(service, profile, previous,
                detail => { if (!ct.IsCancellationRequested) progress(detail); },
                issue => { if (!ct.IsCancellationRequested) reportFailure(issue); }, ct);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private void SaveCatalog() => _catalogStore.Save(SavedConnections
        .Select(profile => _catalog.GetValueOrDefault(profile.Name))
        .OfType<CatalogConnection>().ToArray());

    private void InvalidateCatalog(string name)
    {
        if (!_catalog.Remove(name)) return;
        try
        {
            SaveCatalog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CatalogIssues = $"Could not update the saved catalog. {ExceptionReport.Summarize(ex)}";
        }
    }

    private bool CanOpenCatalogResult() => !IsBusy && SelectedCatalogResult is not null;

    [RelayCommand(CanExecute = nameof(CanOpenCatalogResult))]
    private async Task OpenCatalogResultAsync()
    {
        if (SelectedCatalogResult is not { } result ||
            SavedConnections.FirstOrDefault(profile => profile.Name == result.Connection) is not { } profile)
            return;

        if (SelectedConnection == profile)
            LoadConnectionProfile(profile);
        else
            SelectedConnection = profile;
        var settings = profile.ToSettings();
        if (!IsConnected || !SameConnection(_activeSettings, settings) ||
            (result.Bucket is not null && !Buckets.Contains(result.Bucket)))
            await ConnectToAsync(settings, selectDefaults: result.Bucket is null);
        if (!IsConnected) return;

        if (result.Bucket is { } bucket)
        {
            if (!Buckets.Contains(bucket))
            {
                ReportMissingCatalogResult(result);
                return;
            }

            if (SelectedBucket == bucket && result.Scope is { } scope &&
                !Scopes.Any(item => item.Name == scope &&
                    (result.Collection is null || item.Collections.Contains(result.Collection))))
                SelectedBucket = null;
            SelectedBucket = bucket;
            await _schemaScopesLoaded;

            var targetScope = Scopes.FirstOrDefault(item => item.Name == result.Scope);
            if (result.Scope is not null && (targetScope is null ||
                (result.Collection is not null && !targetScope.Collections.Contains(result.Collection))))
            {
                ReportMissingCatalogResult(result);
                return;
            }

            if (IsOffline) ClearLoaded();
            SelectedScope = targetScope;
            SelectedCollection = result.Collection;
            QueryEditor.Picker.SelectedBucket ??= bucket;
        }

        SelectedTabIndex = SchemaExplorerTab;
    }

    private void ReportMissingCatalogResult(CatalogResult result) =>
        Report($"'{result.Path}' could not be found. Refresh the project catalog.", StatusKind.Error);

    private static bool SameConnection(ConnectionSettings? first, ConnectionSettings second) =>
        first is not null && first.ConnectionString == second.ConnectionString &&
        first.Username == second.Username && first.Password == second.Password &&
        first.UseNetworkResolutionExternal == second.UseNetworkResolutionExternal;
}
