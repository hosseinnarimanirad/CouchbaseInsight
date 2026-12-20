using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Data;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchbaseInsight.Models;
using CouchbaseInsight.Services;

namespace CouchbaseInsight.ViewModels;

public sealed partial class QueryPage(QueryEditorViewModel editor, int number) : WorkspaceTab(0, $"Untitled {number}", "\uE943")
{
    internal string Placeholder { get; } = $"Untitled {number}";
    internal QueryEditorViewModel Editor { get; } = editor;
    internal SavedQuery? Saved;
    internal string? Owner;
    internal string Name = "", Folder = "", Tags = "";
    internal bool Dirty;
    internal QueryOutput Output = new();
    internal int Row = -1;
    internal Guid TabId { get; } = Guid.NewGuid();
    internal Guid HistoryRun;
    internal Guid? SnapshotQueryId;
}

internal sealed record QueryOutput(string Json = "", IReadOnlyList<JsonElement>? Rows = null,
    int Count = -1, string Summary = "", string? Statement = null, bool Table = false,
    string Hint = "Run a query to see its rows here. Ctrl+F searches JSON.", string Target = "", int Session = 0, string Variables = "");

// Do not retain credentials or rely on the shortened "first host + N" caption.
internal sealed record HistoryTarget(string Address, string Username, bool External)
{
    internal string Description
    {
        get
        {
            var info = ConnectionStringInspector.Inspect(Address);
            return $"{Username} · {info.Scheme}://{string.Join(", ", info.Seeds)}" +
                   (External ? " (external network)" : "");
        }
    }
}

public sealed record HistoryEntry(DateTime Started, string Target, string Statement, string Outcome, long Milliseconds)
{
    internal string Variables { get; init; } = "";
    internal QueryOutput? Output { get; init; }
    internal int Session { get; init; }
    internal Guid RunId { get; } = Guid.NewGuid();
    internal Guid SourceTabId { get; init; }
    internal Guid? SavedQueryId { get; init; }
    internal HistoryTarget? Connection { get; init; }
    public string Caption => $"{Started:yyyy-MM-dd HH:mm:ss}  ·  {Target}  ·  {Milliseconds:N0} ms";
    public string Preview => Statement.ReplaceLineEndings(" ");
}

public partial class MainViewModel
{
    internal WorkspaceLayout Layout { get; private set; } = new();

    private void RestorePages()
    {
        Layout = WorkspaceLayout.Load(_projectDirectory);
        ExplorerVisible = !Layout.Docked || Layout.Navigation;
        DetailsVisible = Layout.Docked && Layout.Details;
        BuilderVisible = Layout.Builder;
        InspectorVisible = !Layout.Docked || Layout.Inspector;
        DetailTabIndex = Math.Clamp(Layout.Detail, 0, 1);
        SelectedTabIndex = Math.Clamp(Layout.Section, 0, 4);
        if (Layout.Pages.Count == 0) return;
        var queries = SavedConnections.SelectMany(p => _queryStore!.ForConnection(p.Name))
            .ToLookup(q => q.Id);
        foreach (var bookmark in Layout.Pages)
        {
            var page = new QueryPage(new QueryEditorViewModel(_couchbase, Buckets, Report), ++_nextPage);
            if (bookmark.Id is { } id)
            {
                if (queries[id].FirstOrDefault() is not { } query) continue;
                page.Saved = query;
                page.Title = page.Name = query.Name;
                page.Folder = query.Folder;
                page.Tags = string.Join(", ", query.Tags);
                page.Editor.Load(query.Statement);
                page.Editor.LoadVariables(query.Variables);
                page.Editor.CaretOffset = Math.Clamp(bookmark.Caret, 0, query.Statement.Length);
            }
            Pages.Add(page);
        }
        if (Pages.Count == 1) return;
        var initial = _page;
        ActivatePage(Pages[1 + Math.Clamp(Layout.Page, 0, Pages.Count - 2)]);
        Pages.Remove(initial);
    }

    internal void SaveLayout()
    {
        if (_projectDirectory == null) return;
        Layout.Page = Pages.IndexOf(_page);
        Layout.Pages = Pages.Select(p => new PageBookmark((p == _page ? _openQuery : p.Saved)?.Id,
            p.Editor.CaretOffset)).ToList();
        Layout.Section = SelectedTabIndex == SnapshotTab ? QueryTab : SelectedTabIndex;
        Layout.Tools = Tabs.Where(t => t.Section is >= 1 and <= 4).Select(t => t.Section).ToArray();
        Layout.Docked = true;
        Layout.Detail = SchemaSession.DetailTabIndex;
        Layout.Details = DetailsVisible;
        Layout.Builder = BuilderVisible;
        Layout.Inspector = InspectorVisible;
        try { Layout.Save(_projectDirectory); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Report($"Could not save workspace layout: {ex.Message}", StatusKind.Error);
        }
    }

    public ObservableCollection<QueryPage> Pages { get; } = [];
    public ObservableCollection<HistoryEntry> History { get; } = [];
    private QueryHistoryStore? _historyStore;
    public ICollectionView HistoryView { get; private set; } = null!;
    [ObservableProperty] private string _historyFilter = "";

    private void InitHistory()
    {
        HistoryView = CollectionViewSource.GetDefaultView(History);
        HistoryView.Filter = value => value is HistoryEntry entry &&
            (Matches(entry.Statement, HistoryFilter) || Matches(entry.Caption, HistoryFilter) ||
             Matches(entry.Outcome, HistoryFilter) || Matches(entry.Variables, HistoryFilter) ||
             Matches(entry.Connection?.Username, HistoryFilter));
        if (_projectDirectory == null) return;
        _historyStore = new QueryHistoryStore(_projectDirectory);
        try
        {
            var entries = _historyStore.Load(out var skipped);
            foreach (var entry in entries) History.Add(entry);
            if (skipped > 0) Report($"Could not read {skipped} history entries.", StatusKind.Error);
        }
        catch (Exception ex) when (QueryHistoryStore.IsStorageError(ex))
        {
            Report($"Could not load query history. {ex.Message}", StatusKind.Error);
        }
    }

    partial void OnHistoryFilterChanged(string value) => HistoryView.Refresh();

    private QueryPage _page = null!;
    private bool _changingPage;
    private int _session, _resultSession, _nextPage;
    public QueryPage ActivePage => _page;
    public bool CanChangePage => !IsWriteConfirmVisible;
    public bool HasUnsavedPages => IsQueryDirty || Pages.Any(p => p != _page && p.Dirty);

    [ObservableProperty] private bool _historyVisible;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InspectedJson))]
    private bool _inspectorVisible;
    [ObservableProperty] private bool _detailsVisible = true;
    [ObservableProperty] private bool _builderVisible;
    [ObservableProperty] private int _inspectedIndex = -1;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviousResultMessage))]
    private string _resultTarget = "";

    public string InspectedJson => InspectorVisible && InspectedIndex >= 0 && InspectedIndex < QueryRows.Count
        ? JsonSerializer.Serialize(QueryRows[InspectedIndex], JsonText.Readable) : "";

    partial void OnInspectedIndexChanged(int value) => OnPropertyChanged(nameof(InspectedJson));

    private QueryOutput CaptureOutput() => new(QueryResult, QueryRows, QueryRowCount,
        QueryResultSummary, _executedStatement, ShowQueryTable, ResultHint, ResultTarget, _resultSession, _executedVariables);

    private void ApplyOutput(QueryOutput output, int row = -1)
    {
        QueryResult = output.Json;
        QueryRows = output.Rows ?? [];
        QueryRowCount = output.Count;
        QueryResultSummary = output.Summary;
        _resultSession = output.Session;
        ResultTarget = output.Target;
        OnPropertyChanged(nameof(PreviousResultMessage));
        ResultHint = output.Hint;
        ShowQueryTable = output.Table;
        InspectedIndex = QueryRows.Count == 0 ? -1 : Math.Clamp(row, 0, QueryRows.Count - 1);
        _executedVariables = output.Variables;
        _executedStatement = output.Statement;
        OnPropertyChanged(nameof(IsPreviousResult));
        OnPropertyChanged(nameof(InspectedJson));
    }

    private void SnapshotPage()
    {
        _page.Saved = _openQuery;
        _page.Owner = _openQuery?.Connection ?? QueryOwner;
        _page.Name = QueryName;
        _page.Folder = QueryFolder;
        _page.Tags = QueryTags;
        _page.Dirty = IsQueryDirty;
        _page.Output = CaptureOutput();
        _page.Row = InspectedIndex;
    }

    [RelayCommand]
    private void ActivatePage(QueryPage? page)
    {
        if (page is null || page == _page || !CanChangePage || !Pages.Contains(page)) return;
        SnapshotPage();
        _changingPage = true;
        try
        {
            QueryEditor.PropertyChanged -= OnQueryEditorChanged;
            _page = page;
            _openQuery = null;
            var ownerName = page.Saved?.Connection ?? page.Owner;
            if (ownerName != null && ownerName != QueryOwner &&
                SavedConnections.FirstOrDefault(c => c.Name == ownerName) is { } owner)
                SelectedConnection = owner;
            _openQuery = SavedQueries.Any(q => q.Id == page.Saved?.Id) ? page.Saved : null;
            IsQueryRunning = page.Running;
            QueryEditor = page.Editor;
            QueryEditor.PropertyChanged += OnQueryEditorChanged;
            if (IsConnected && QueryEditor.Picker.SelectedBucket == null &&
                SqlText.FirstKeyspace(QueryEditor.Statement) is { } path)
                _ = QueryEditor.Picker.SelectAsync(path.Bucket, path.Scope, path.Collection);
            QueryName = page.Name;
            QueryFolder = page.Folder;
            QueryTags = page.Tags;
            OnPropertyChanged(nameof(QueryEditor));
            OnPropertyChanged(nameof(ActivePage));
            if (Tabs.Count > 0 && SelectedTabIndex == QueryTab) RevealTab();
            ApplyOutput(page.Output, page.Row);
            page.Output = new(); // the active page's output now lives in the bound properties
            SelectSavedQuerySilently(SavedQueries.FirstOrDefault(q => q.Id == _openQuery?.Id));
            RunQueryCommand.NotifyCanExecuteChanged();
            OnQueryEditStateChanged();
        }
        finally { _changingPage = false; }
    }

    private void AddPage()
    {
        var page = new QueryPage(new QueryEditorViewModel(_couchbase, Buckets, Report), ++_nextPage);
        Pages.Add(page);
        Tabs.Add(page);
        ActivatePage(page);
    }

    [RelayCommand]
    private void ClosePage()
    {
        if (_page.Running)
        {
            Report("Cancel the running query before closing its tab.", StatusKind.Busy);
            return;
        }
        if (!CanChangePage || !ConfirmLeavingOpenQuery()) return;
        var old = _page;
        if (Pages.Count == 1) AddPage();
        else ActivatePage(Pages[old == Pages[0] ? 1 : Pages.IndexOf(old) - 1]);
        Pages.Remove(old);
        Tabs.Remove(old);
        old.Editor.Picker.Reset();
    }

    public bool ConfirmClose()
    {
        var original = _page;
        foreach (var page in Pages.ToArray())
        {
            if (!(page == _page ? IsQueryDirty : page.Dirty)) continue;
            if (!CanChangePage) return false;
            ActivatePage(page);
            if (!ConfirmLeavingOpenQuery())
            {
                SelectedTabIndex = QueryTab;
                DetailsVisible = true;
                return false;
            }
        }
        ActivatePage(original);
        return true;
    }

    private HistoryTarget? ActiveHistoryTarget => _activeSettings is { } settings
        ? new(settings.ConnectionString, settings.Username, settings.UseNetworkResolutionExternal)
        : null;

    private void RememberRun(QueryPage page, string statement, DateTime started, Stopwatch watch, string outcome,
        QueryOutput output, HistoryTarget? connection, Guid? savedQueryId)
    {
        var entry = new HistoryEntry(started, output.Target, statement, outcome, watch.ElapsedMilliseconds)
        {
            // Keep a bounded set of full snapshots. Large results stay in their original tab.
            SourceTabId = page.TabId,
            SavedQueryId = savedQueryId,
            Session = output.Session,
            Connection = connection,
            Variables = output.Variables,
            Output = output.Json.Length <= 250_000 && (output.Rows?.Count ?? 0) <= 2000 ? output : null
        };
        page.HistoryRun = entry.RunId;
        History.Insert(0, entry);
        if (History.Count > QueryHistoryStore.Limit) History.RemoveAt(History.Count - 1);
        try { _historyStore?.Append(entry); }
        catch (Exception ex) when (QueryHistoryStore.IsStorageError(ex))
        {
            Report($"Could not save query history. {ex.Message}", StatusKind.Error);
        }
    }

    [RelayCommand]
    private void ClearHistory()
    {
        try { _historyStore?.Clear(); }
        catch (Exception ex) when (QueryHistoryStore.IsStorageError(ex))
        {
            Report($"Could not clear query history. {ex.Message}", StatusKind.Error);
            return;
        }
        History.Clear();
        HistoryFilter = "";
    }

    [RelayCommand]
    private void OpenHistory(HistoryEntry? item)
    {
        if (item is null || !CanChangePage) return;
        // A tab can have many runs. Restored tabs and older history files have no shared run ID.
        // Navigation must never replace a newer result, a running operation or a draft.
        bool MatchesQuery(QueryPage p) =>
            p.Editor.Statement == item.Statement && p.Editor.Variables == item.Variables;

        var page = Pages.FirstOrDefault(p => p.HistoryRun == item.RunId && MatchesQuery(p))
            ?? Pages.FirstOrDefault(p => p.TabId == item.SourceTabId && MatchesQuery(p))
            ?? Pages.FirstOrDefault(p => MatchesQuery(p) && (item.SavedQueryId == null ||
                (p == _page ? _openQuery : p.Saved)?.Id == item.SavedQueryId))
            ?? Pages.FirstOrDefault(p => p.SnapshotQueryId == item.SavedQueryId && MatchesQuery(p));
        if (page != null) SelectTab(page);
        else OpenHistorySnapshot(item);
    }

    private void OpenHistorySnapshot(HistoryEntry item)
    {
        AddPage();
        _page.HistoryRun = item.RunId;
        _page.SnapshotQueryId = item.SavedQueryId;
        QueryEditor.Load(item.Statement);
        QueryEditor.LoadVariables(item.Variables);
        ApplyOutput(item.Output ?? new(Hint: "Large result not retained. Run again to inspect the rows."));
        SelectedTabIndex = QueryTab;
    }

    private bool CanRunHistory() => CanChangePage && IsConnected && !IsProjectBusy;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RerunHistoryAsync(HistoryEntry? item)
    {
        if (item is null || !CanRunHistory()) return;
        var active = ActiveHistoryTarget;
        var session = _session;
        if (item.Connection != null && active != null)
        {
            if (item.Connection != active)
            {
                var choice = PromptWindow.Ask("Run on a different connection?",
                    $"Original connection\n{item.Connection.Description}\n\nActive connection\n{active.Description}\n\n" +
                    "The statement and its original variables will be sent to the active connection.",
                    "Run on active", "Open only");
                if (choice == PromptWindow.Choice.Cancel || !CanChangePage) return;
                if (choice == PromptWindow.Choice.Alternative) { OpenHistorySnapshot(item); return; }
            }
        }
        else if (item.Session != session || item.Target != ConnectionSummary)
        {
            OpenHistorySnapshot(item);
            Report("The original connection could not be verified. Review the query before running it.", StatusKind.Idle);
            return;
        }

        if (session != _session || active != ActiveHistoryTarget || !CanRunHistory()) return;
        OpenHistorySnapshot(item);
        if (RunQueryCommand.CanExecute(null)) await RunQueryCommand.ExecuteAsync(null);
    }
}
