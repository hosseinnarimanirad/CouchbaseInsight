using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchbaseInsight.Models;
using CouchbaseInsight.Services;

namespace CouchbaseInsight.ViewModels;

public enum ExplorerDestination { Schema, Documents, Query }

public partial class MainViewModel
{
    [ObservableProperty] private bool _explorerVisible;
    [ObservableProperty] private string _explorerFilter = "";
    [ObservableProperty] private IReadOnlyList<CatalogResult> _explorerRoots = [];

    partial void OnExplorerVisibleChanged(bool value)
    {
        if (value) RefreshExplorer();
    }

    partial void OnConnectionSummaryChanged(string value)
    {
        foreach (var tool in LiveTools()) tool.ConnectionSummary = value;
        RefreshExplorer();
    }
    partial void OnExplorerFilterChanged(string value) => RefreshExplorer();
    partial void OnDocumentCollectionsChanged(IReadOnlyList<DocumentCollection> value)
    {
        foreach (var tool in LiveTools())
        {
            if (tool.SelectedDocumentCollection is { } selected && !value.Contains(selected))
                tool.SelectedDocumentCollection = null;
            tool.DocumentCollections = value;
        }
        RefreshExplorer();
    }

    private void RefreshExplorer()
    {
        if (!ExplorerVisible) return;
        var roots = new List<CatalogResult>();
        if (IsConnected)
        {
            var name = ConnectionSummary;
            var buckets = DocumentCollections.GroupBy(c => c.Bucket).Select(bucket =>
                new CatalogResult(name, bucket.Key)
                {
                    Live = true,
                    Children = bucket.GroupBy(c => c.Scope).Select(scope =>
                        new CatalogResult(name, bucket.Key, scope.Key)
                        {
                            Live = true,
                            Children = scope.Select(c => new CatalogResult(name, c.Bucket, c.Scope, c.Name)
                                { Live = true }).ToArray()
                        }).ToArray()
                }).ToArray();
            roots.Add(new CatalogResult(name) { Live = true, Children = buckets, IsExpanded = true });
        }
        roots.AddRange(_catalogTree);
        var filter = ExplorerFilter.Trim();
        ExplorerRoots = filter.Length == 0 ? roots : FilterCatalogTree(roots, filter, filter.Contains('/'));
    }

    public async Task NavigateAsync(CatalogResult node, ExplorerDestination destination)
    {
        if (IsProjectBusy || !CanChangePage) return;
        if (!node.Live)
        {
            var profile = SavedConnections.FirstOrDefault(c => c.Name == node.Connection);
            if (profile is null) return;
            if (IsBusy && (!SameConnection(_activeSettings, profile.ToSettings()) ||
                (node.Bucket != null && !Buckets.Contains(node.Bucket))))
            {
                Report("Finish or cancel running tabs before changing clusters.", StatusKind.Error);
                return;
            }
            if (SelectedConnection == profile) LoadConnectionProfile(profile);
            else SelectedConnection = profile;
            var settings = profile.ToSettings();
            if (!IsConnected || !SameConnection(_activeSettings, settings) ||
                (node.Bucket is not null && !Buckets.Contains(node.Bucket)))
                await ConnectToAsync(settings, selectDefaults: node.Bucket is null);
            if (!IsConnected || !SameConnection(_activeSettings, settings)) return;
        }
        if (!IsConnected) return;
        if (destination == ExplorerDestination.Schema)
        {
            await OpenLiveTab(SchemaExplorerTab).NavigateSchemaAsync(node);
            return;
        }
        if (node.Bucket is null || node.Scope is null || node.Collection is null) return;
        var collection = new DocumentCollection(node.Bucket, node.Scope, node.Collection);
        if (!DocumentCollections.Contains(collection))
        {
            ReportMissingCatalogResult(node);
            return;
        }
        if (destination == ExplorerDestination.Documents)
        {
            OpenLiveTab(DocumentsTab).SelectedDocumentCollection = collection;
        }
        else
        {
            var path = SqlText.Keyspace(node.Bucket, node.Scope, node.Collection);
            AddPage();
            QueryEditor.Load($"SELECT META(c).id, c.*\nFROM {path} AS c\nLIMIT 50;");
            SelectedTabIndex = QueryTab;
        }
    }

    [RelayCommand]
    private void ToggleExplorer() => ExplorerVisible = !ExplorerVisible;
}
