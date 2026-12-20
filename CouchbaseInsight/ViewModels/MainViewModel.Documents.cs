using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Couchbase.Core.Exceptions;
using Couchbase.Core.Exceptions.KeyValue;
using CouchbaseInsight.Models;
using CouchbaseInsight.Services;

namespace CouchbaseInsight.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private int _documentViewIndex;
    private const int DocumentPageSize = 50;
    private readonly Stack<string?> _previousDocumentPages = new();
    private string? _documentPageStart;
    private string? _nextDocumentPage;
    private bool _documentsShowingSearch;

    [ObservableProperty] private IReadOnlyList<DocumentCollection> _documentCollections = [];
    [ObservableProperty] private DocumentCollection? _selectedDocumentCollection;
    [ObservableProperty] private string _documentKey = "";
    [ObservableProperty] private IReadOnlyList<DocumentRow> _documentRows = [];
    [ObservableProperty] private IReadOnlyList<string> _documentFields = [];
    [ObservableProperty] private bool _hasNonObjectDocuments;
    [ObservableProperty] private DocumentRow? _selectedDocument;
    [ObservableProperty] private string _selectedDocumentJson = "";
    [ObservableProperty] private string _documentListSummary = "Select a collection to browse or find a document.";

    private bool CanLoadDocumentCollections() => IsConnected && !IsBusy && !Shell.IsBusy;

    [RelayCommand(CanExecute = nameof(CanLoadDocumentCollections))]
    private Task LoadDocumentCollectionsAsync() => _owner?.LoadDocumentCollectionsAsync() ?? RunGuarded("Loading collections…", async () =>
        await LoadDocumentCollectionsAsync(await _couchbase.GetBucketsAsync()));

    private async Task LoadDocumentCollectionsAsync(IReadOnlyList<string> buckets)
    {
        var collections = new List<DocumentCollection>();
        var failures = new List<string>();
        foreach (var bucket in buckets)
        {
            IReadOnlyList<ScopeInfo> scopes;
            try
            {
                scopes = await _couchbase.GetScopesAsync(bucket);
            }
            catch (Exception ex)
            {
                failures.Add($"{bucket}: {ExceptionReport.Summarize(ex)}");
                continue;
            }

            foreach (var scope in scopes)
                foreach (var collection in scope.Collections)
                    collections.Add(new DocumentCollection(bucket, scope.Name, collection));
        }

        SelectedDocumentCollection = null;
        DocumentCollections = collections;
        DocumentListSummary = collections.Count == 0
            ? "No collections available. Refresh to try again."
            : "Select a collection to browse or find a document.";
        if (failures.Count > 0)
        {
            Report($"Could not load collections in {failures.Count} bucket(s).", StatusKind.Error);
            Diagnostics = string.Join(Environment.NewLine, failures);
        }
        else
        {
            Report($"Found {collections.Count} collection(s).", StatusKind.Ok);
        }
    }

    partial void OnSelectedDocumentCollectionChanged(DocumentCollection? value)
    {
        UpdateLiveTitle();
        ResetDocumentPage();
        DocumentKey = "";
        DocumentListSummary = value is null
            ? "Select a collection to browse or find a document."
            : "Browse the collection or enter an exact document ID.";
        UpdateDocumentCommands();
        if (CanBrowseDocuments()) _ = BrowseDocumentsAsync();
    }

    partial void OnSelectedDocumentChanged(DocumentRow? value)
    {
        SelectedDocumentJson = FormatDocument(value);
        UpdateDocumentCommands();
    }

    private static string FormatDocument(DocumentRow? value) =>
        value?.Document.ValueKind switch
        {
            null => "",
            JsonValueKind.Undefined => "(Binary document)",
            _ => JsonSerializer.Serialize(value.Document, JsonText.Readable)
        };

    partial void OnDocumentKeyChanged(string value) => FindDocumentCommand.NotifyCanExecuteChanged();
    partial void OnIsBusyChanged(bool value)
    {
        UpdateDocumentCommands();
        foreach (var tool in LiveTools()) tool.LoadDocumentCollectionsCommand.NotifyCanExecuteChanged();
    }
    partial void OnAllowWritesChanged(bool value)
    {
        UpdateDocumentCommands();
        if (_owner != null) _owner.AllowWrites = value;
        else foreach (var tool in LiveTools()) tool.AllowWrites = value;
    }

    private void ResetDocumentExplorer()
    {
        SelectedDocumentCollection = null;
        DocumentCollections = [];
        DocumentListSummary = "Select a collection to browse or find a document.";
    }

    private void ResetDocumentPage()
    {
        _previousDocumentPages.Clear();
        _documentPageStart = null;
        _nextDocumentPage = null;
        _documentsShowingSearch = false;
        ShowDocuments([]);
    }

    private void ShowDocuments(IReadOnlyList<DocumentRow> documents)
    {
        DocumentFields = documents.Where(row => row.Document.ValueKind == JsonValueKind.Object)
            .SelectMany(row => row.Document.EnumerateObject().Select(field => field.Name))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        HasNonObjectDocuments = documents.Any(row => row.Document.ValueKind != JsonValueKind.Object);
        DocumentRows = documents;
        SelectedDocument = documents.FirstOrDefault();
    }

    private bool CanBrowseDocuments() => IsConnected && !IsBusy && SelectedDocumentCollection is not null;
    private bool CanFindDocument() => CanBrowseDocuments() && DocumentKey.Length > 0;
    private bool CanPreviousDocumentPage() => CanBrowseDocuments() && _previousDocumentPages.Count > 0;
    private bool CanNextDocumentPage() => CanBrowseDocuments() && _nextDocumentPage is not null;
    private bool CanCreateDocument() => CanBrowseDocuments() && AllowWrites;
    private bool CanDuplicateDocument() => CanCreateDocument() &&
        SelectedDocument is { Document.ValueKind: not JsonValueKind.Undefined };
    private bool CanDeleteDocument() => CanCreateDocument() && SelectedDocument is { Cas: > 0 };

    private void UpdateDocumentCommands()
    {
        LoadDocumentCollectionsCommand.NotifyCanExecuteChanged();
        BrowseDocumentsCommand.NotifyCanExecuteChanged();
        FindDocumentCommand.NotifyCanExecuteChanged();
        PreviousDocumentPageCommand.NotifyCanExecuteChanged();
        NextDocumentPageCommand.NotifyCanExecuteChanged();
        CreateDocumentCommand.NotifyCanExecuteChanged();
        DuplicateDocumentCommand.NotifyCanExecuteChanged();
        DeleteDocumentCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanBrowseDocuments))]
    private Task BrowseDocumentsAsync() => LoadDocumentPageAsync(null, _previousDocumentPages.Clear);

    [RelayCommand(CanExecute = nameof(CanPreviousDocumentPage))]
    private Task PreviousDocumentPageAsync() =>
        LoadDocumentPageAsync(_previousDocumentPages.Peek(), () => _previousDocumentPages.Pop());

    [RelayCommand(CanExecute = nameof(CanNextDocumentPage))]
    private Task NextDocumentPageAsync()
    {
        var previousStart = _documentPageStart;
        return LoadDocumentPageAsync(_nextDocumentPage, () => _previousDocumentPages.Push(previousStart));
    }

    private Task LoadDocumentPageAsync(string? afterKey, Action updateHistory) =>
        RunGuarded("Browsing documents…", async ct =>
        {
            var documents = await _couchbase.BrowseDocumentsAsync(
                SelectedDocumentCollection!, afterKey, DocumentPageSize + 1, ct);
            ct.ThrowIfCancellationRequested();
            updateHistory();
            _documentPageStart = afterKey;
            _nextDocumentPage = documents.Count > DocumentPageSize ? documents[DocumentPageSize - 1].Key : null;
            _documentsShowingSearch = false;
            DocumentKey = "";
            ShowDocuments(documents.Take(DocumentPageSize).ToArray());
            DocumentListSummary = DocumentPageSummary();
            Report($"Showing documents in {SelectedDocumentCollection!.Path}.", StatusKind.Ok);
        }, cancellable: true);

    private string DocumentPageSummary() => DocumentRows.Count == 0
        ? "No documents on this page."
        : $"Page {_previousDocumentPages.Count + 1} · {DocumentRows.Count} document(s)";

    [RelayCommand(CanExecute = nameof(CanFindDocument))]
    private Task FindDocumentAsync() => RunGuarded("Finding document by ID…", FindSelectedDocumentAsync, cancellable: true);

    private async Task FindSelectedDocumentAsync(CancellationToken ct)
    {
        var key = DocumentKey;
        var document = await _couchbase.GetDocumentAsync(SelectedDocumentCollection!, key, ct);
        ct.ThrowIfCancellationRequested();
        ShowDocumentSearch(document);
        Report(DocumentListSummary, document is null ? StatusKind.Idle : StatusKind.Ok);
    }

    private void ShowDocumentSearch(DocumentRow? document)
    {
        ResetDocumentPage();
        _documentsShowingSearch = true;
        ShowDocuments(document is null ? [] : [document]);
        DocumentListSummary = document is null ? "No document found with that ID." : "1 document";
    }

    [RelayCommand(CanExecute = nameof(CanCreateDocument))]
    private void CreateDocument() => OpenDocumentDraft("New document", "{}");

    [RelayCommand(CanExecute = nameof(CanDuplicateDocument))]
    private void DuplicateDocument() => OpenDocumentDraft("Duplicate document", SelectedDocumentJson);

    private void OpenDocumentDraft(string title, string json)
    {
        var collection = SelectedDocumentCollection!;
        var window = new DocumentDraftWindow(title, $"{ConnectionSummary} · {collection.Path}", json,
            (key, document) => SaveDocumentDraftAsync(collection, key, document), CancelActivity)
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();
    }

    private async Task<string?> SaveDocumentDraftAsync(DocumentCollection collection, string key, JsonElement document)
    {
        if (!CanCreateDocument() || SelectedDocumentCollection != collection)
            return "The selected collection or write access changed. Reopen the editor to continue.";

        string? error = null;
        await RunGuarded("Creating document…", async ct =>
        {
            DocumentRow inserted;
            try
            {
                inserted = await _couchbase.InsertDocumentAsync(collection, key, document, ct);
            }
            catch (DocumentExistsException)
            {
                error = "A document with this ID already exists. Enter a different ID.";
                Report(error, StatusKind.Error);
                return;
            }

            DocumentKey = key;
            ShowDocumentSearch(inserted);
            Report($"Created document '{key}'.", StatusKind.Ok);
        }, cancellable: true, documentWrite: true);
        return error ?? (StatusLevel == StatusKind.Error ? Status : null);
    }

    [RelayCommand(CanExecute = nameof(CanDeleteDocument))]
    private async Task DeleteDocumentAsync()
    {
        var collection = SelectedDocumentCollection!;
        var document = SelectedDocument!;
        var answer = MessageBox.Show(Application.Current.MainWindow,
            $"Delete document '{document.Key}' from {collection.Path} on {ConnectionSummary}?",
            "Delete document", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        await RunGuarded("Deleting document…", async ct =>
        {
            try
            {
                await _couchbase.RemoveDocumentAsync(collection, document.Key, document.Cas, ct);
            }
            catch (CasMismatchException)
            {
                Report("The document changed. Find it again by ID before deleting.", StatusKind.Error);
                return;
            }
            catch (DocumentNotFoundException)
            {
                RemoveDocumentFromResults(document.Key);
                Report($"Document '{document.Key}' was already gone.", StatusKind.Idle);
                return;
            }

            RemoveDocumentFromResults(document.Key);
            Report($"Deleted document '{document.Key}'.", StatusKind.Ok);
        }, cancellable: true, documentWrite: true);
    }

    private void RemoveDocumentFromResults(string key)
    {
        if (_documentsShowingSearch)
        {
            ShowDocumentSearch(null);
            return;
        }

        ShowDocuments(DocumentRows.Where(row => row.Key != key).ToArray());
        DocumentListSummary = DocumentPageSummary();
    }
}
