using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchbaseInsight.Models;
using CouchbaseInsight.Services;

namespace CouchbaseInsight.ViewModels;

public sealed record ProjectDocumentMatch(string Connection, DocumentCollection Collection, string Key);

public partial class MainViewModel
{
    private const int DocumentsTab = 2;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchProjectDocumentsCommand))]
    private string _projectDocumentKey = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenProjectDocumentCommand))]
    private ProjectDocumentMatch? _selectedProjectDocument;

    [ObservableProperty] private string _projectSearchSummary = "";
    [ObservableProperty] private string _projectSearchIssues = "";
    public ObservableCollection<ProjectDocumentMatch> ProjectDocumentMatches { get; } = [];

    partial void OnProjectDocumentKeyChanged(string value) => ResetProjectDocumentSearch();

    private void ResetProjectDocumentSearch()
    {
        SelectedProjectDocument = null;
        ProjectDocumentMatches.Clear();
        ProjectSearchSummary = "";
        ProjectSearchIssues = "";
        SearchProjectDocumentsCommand.NotifyCanExecuteChanged();
    }

    private bool CanSearchProjectDocuments() => !IsBusy && ProjectDocumentKey.Length > 0 && SavedConnections.Count > 0;

    [RelayCommand(CanExecute = nameof(CanSearchProjectDocuments))]
    private Task SearchProjectDocumentsAsync() => SearchProjectDocumentsAsync(static () => new CouchbaseService());

    internal Task SearchProjectDocumentsAsync(Func<ICouchbaseService> createService) =>
        RunGuarded("Searching for document ID…", async ct =>
        {
            ResetProjectDocumentSearch();
            var key = ProjectDocumentKey;
            var profiles = SavedConnections.ToArray();
            var failures = new List<string>();
            var checkedCount = 0;
            var completed = 0;
            ActivityPercent = 0;

            void Progress(string detail)
            {
                if (ct.IsCancellationRequested) return;
                SetActivity($"Connection {completed + 1} of {profiles.Length} · {checkedCount:N0} collections checked · " +
                    $"{ProjectDocumentMatches.Count:N0} matches{Environment.NewLine}{detail}");
            }

            async Task SearchConnectionAsync(ConnectionProfile profile)
            {
                // This task owns the session even if cancellation ends the UI wait during bootstrap.
                try
                {
                    await using var service = createService();
                    await service.ConnectAsync(profile.ToSettings(), ct);
                    ct.ThrowIfCancellationRequested();
                    foreach (var bucket in await service.GetBucketsAsync(ct))
                    {
                        ct.ThrowIfCancellationRequested();
                        Progress($"{profile.Name} / {bucket}");
                        IReadOnlyList<ScopeInfo> scopes;
                        try
                        {
                            scopes = await service.GetScopesAsync(bucket, ct);
                        }
                        catch (Exception ex) when (!ct.IsCancellationRequested)
                        {
                            failures.Add($"{profile.Name} / {bucket}: {ExceptionReport.Summarize(ex)}");
                            continue;
                        }

                        foreach (var scope in scopes)
                        foreach (var name in scope.Collections)
                        {
                            ct.ThrowIfCancellationRequested();
                            var collection = new DocumentCollection(bucket, scope.Name, name);
                            var path = $"{profile.Name} / {collection.Path}";
                            Progress(path);
                            try
                            {
                                var found = await service.DocumentExistsAsync(collection, key, ct);
                                ct.ThrowIfCancellationRequested();
                                checkedCount++;
                                if (found) ProjectDocumentMatches.Add(new ProjectDocumentMatch(profile.Name, collection, key));
                            }
                            catch (Exception ex) when (!ct.IsCancellationRequested)
                            {
                                failures.Add($"{path}: {ExceptionReport.Summarize(ex)}");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested)
                        failures.Add($"{profile.Name}: {ExceptionReport.Summarize(ex)}");
                }
            }

            try
            {
                foreach (var profile in profiles)
                {
                    ct.ThrowIfCancellationRequested();
                    Progress($"Connecting to {profile.Name}");
                    await SearchConnectionAsync(profile).WaitAsync(ct);
                    ct.ThrowIfCancellationRequested();
                    completed++;
                    ActivityPercent = completed * 100.0 / profiles.Length;
                }
            }
            finally
            {
                ProjectSearchIssues = string.Join(Environment.NewLine, failures);
                var prefix = ct.IsCancellationRequested ? "Cancelled · " : failures.Count > 0 ? "Partial results · " : "";
                ProjectSearchSummary = $"{prefix}{ProjectDocumentMatches.Count:N0} matches · " +
                    $"{checkedCount:N0} collections checked · {completed} of {profiles.Length} connections processed";
                SelectedProjectDocument = ProjectDocumentMatches.FirstOrDefault();
            }
            Report(ProjectSearchSummary, failures.Count > 0 ? StatusKind.Error : StatusKind.Ok);
        }, cancellable: true, showImmediately: true);

    private bool CanOpenProjectDocument() => !IsBusy && SelectedProjectDocument is not null;

    [RelayCommand(CanExecute = nameof(CanOpenProjectDocument))]
    private async Task OpenProjectDocumentAsync()
    {
        if (SelectedProjectDocument is not { } match ||
            SavedConnections.FirstOrDefault(item => item.Name == match.Connection) is not { } profile) return;

        if (SelectedConnection == profile) LoadConnectionProfile(profile);
        else SelectedConnection = profile;
        var settings = profile.ToSettings();
        if (!IsConnected || !SameConnection(_activeSettings, settings) || !DocumentCollections.Contains(match.Collection))
            await ConnectToAsync(settings, selectDefaults: false);
        if (!IsConnected) return;

        if (!DocumentCollections.Contains(match.Collection))
        {
            Report($"Collection unavailable: {match.Collection.Path}", StatusKind.Error);
            return;
        }

        await RunGuarded("Opening document…", async () =>
        {
            // Select while busy so the Documents tab skips its automatic SQL++ browse.
            SelectedDocumentCollection = match.Collection;
            ResetDocumentPage();
            DocumentKey = match.Key;
            SelectedTabIndex = DocumentsTab;
            await FindSelectedDocumentAsync();
        });
    }
}
