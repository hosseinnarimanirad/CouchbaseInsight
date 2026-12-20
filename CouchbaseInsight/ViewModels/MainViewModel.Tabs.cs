using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CouchbaseInsight.ViewModels;

public partial class WorkspaceTab(int section, string title, string glyph) : ObservableObject
{
    public int Section { get; } = section;
    public string Glyph { get; } = glyph;
    [ObservableProperty] private string _title = title;
    [ObservableProperty] private bool _running;
    public string? Json { get; init; }
    public string? Source { get; init; }
}

public partial class MainViewModel
{
    private const int SnapshotTab = 5;
    private WorkspaceTab? _snapshot;
    private readonly WorkspaceTab[] _tools =
    [
        new(SchemaExplorerTab, "Schema", "\uE8FD"),
        new(DocumentsTab, "Documents", "\uE8A5"),
        new(3, "Project catalog", "\uE8B7"),
        new(4, "Find by ID", "\uE721")
    ];

    public ObservableCollection<WorkspaceTab> Tabs { get; } = [];
    public WorkspaceTab CurrentTab => SelectedTabIndex switch
    {
        SnapshotTab when _snapshot != null => _snapshot,
        >= 1 and <= 4 => _tools[SelectedTabIndex - 1],
        _ => ActivePage
    };

    private void InitTabs()
    {
        foreach (var page in Pages) Tabs.Add(page);
        foreach (var tool in _tools)
            if (Layout.Tools?.Contains(tool.Section) == true) Tabs.Add(tool);
        RevealTab();
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (Tabs.Count > 0) RevealTab();
    }

    private void RevealTab()
    {
        if (!Tabs.Contains(CurrentTab)) Tabs.Add(CurrentTab);
        OnPropertyChanged(nameof(CurrentTab));
    }

    [RelayCommand]
    private void GoToTool(string? section)
    {
        if (CanChangePage && int.TryParse(section, out var index) && index is >= 0 and <= 4)
            SelectedTabIndex = index;
    }

    public void SelectTab(WorkspaceTab tab)
    {
        if (!CanChangePage || !Tabs.Contains(tab)) return;
        if (tab is QueryPage page) ActivatePage(page);
        if (tab.Section == SnapshotTab) _snapshot = tab;
        if (SelectedTabIndex == tab.Section) RevealTab();
        else SelectedTabIndex = tab.Section;
    }

    [RelayCommand]
    private void CloseTab(WorkspaceTab? tab)
    {
        if (tab == null || !Tabs.Contains(tab) || !CanChangePage) return;
        if (tab is QueryPage page)
        {
            var previous = CurrentTab;
            SelectTab(page);
            ClosePage();
            if (previous != page && Tabs.Contains(previous)) SelectTab(previous);
            return;
        }

        if (tab == CurrentTab) SelectTab(ActivePage);
        Tabs.Remove(tab);
        if (_snapshot == tab) _snapshot = null;
    }

    private void OpenSnapshot(string title, string source, string json, string glyph)
    {
        if (string.IsNullOrEmpty(json) || !CanChangePage) return;
        var tab = new WorkspaceTab(SnapshotTab, title, glyph) { Source = source, Json = json };
        Tabs.Add(tab);
        SelectTab(tab);
    }

    [RelayCommand]
    private void PinDocument()
    {
        if (SelectedDocument is { } doc)
            OpenSnapshot(doc.Key, $"{ConnectionSummary} / {SelectedDocumentCollection?.Path} / {doc.Key}",
                SelectedDocumentJson, "\uE8A5");
    }

    [RelayCommand]
    private void PinSchema()
    {
        if (_report == null) return;
        var path = ShownKeyspace();
        OpenSnapshot($"Schema · {ShownKeyspaceParts()?.Collection ?? "Report"}", path, PrettyJson(_report), "\uE8FD");
    }

    [RelayCommand]
    private void PinRow() => OpenSnapshot($"Row {InspectedIndex + 1}", $"{ResultTarget} / {ActivePage.Title}",
        InspectedJson, "\uE943");

    [RelayCommand]
    private void CopySnapshot() => CopyToClipboard(CurrentTab.Json ?? "", "JSON");
}
