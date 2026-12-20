using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CouchbaseInsight.ViewModels;

public partial class MainViewModel
{
    private readonly MainViewModel? _owner;
    private WorkspaceTab? _liveTab;
    internal MainViewModel Shell => _owner ?? this;
    public MainViewModel SchemaSession => _tools[SchemaExplorerTab - 1].Session!;
    public MainViewModel DocumentsSession => _tools[DocumentsTab - 1].Session!;
    [ObservableProperty] private MainViewModel? _activityOwner;

    // Include the two standby tools even when their rail buttons haven't been used yet.
    private IEnumerable<MainViewModel> LiveTools() =>
        _owner != null ? [] : _tools.Concat(Tabs).Select(t => t.Session).OfType<MainViewModel>().Distinct().ToArray();

    private WorkspaceTab CreateLiveTab(int section)
    {
        var tab = section == SchemaExplorerTab
            ? new WorkspaceTab(section, "Schema", "\uE8FD")
            : new WorkspaceTab(section, "Documents", "\uE8A5");
        var session = new MainViewModel(_couchbase, _store, _projectDirectory, this)
        {
            _liveTab = tab,
            IsConnected = IsConnected,
            ConnectionSummary = ConnectionSummary,
            DocumentCollections = DocumentCollections,
            IsBusy = IsBusy,
            AllowWrites = AllowWrites,
            DetailTabIndex = DetailTabIndex
        };
        tab.Session = session;
        return tab;
    }

    private void SetLiveTab(WorkspaceTab tab)
    {
        if (_tools[tab.Section - 1] == tab) return;
        _tools[tab.Section - 1] = tab;
        OnPropertyChanged(tab.Section == SchemaExplorerTab ? nameof(SchemaSession) : nameof(DocumentsSession));
    }

    private void UpdateLiveTitle()
    {
        if (_liveTab == null) return;
        bool schema = _liveTab.Section == SchemaExplorerTab;
        var name = schema ? ShownKeyspaceParts()?.Collection : SelectedDocumentCollection?.Name;
        _liveTab.Source = schema && name != null ? ShownKeyspace() : SelectedDocumentCollection?.Path;
        _liveTab.Title = (schema ? "Schema" : "Documents") + (name == null ? "" : $" · {name}");
    }

    private MainViewModel OpenLiveTab(int section)
    {
        var tab = _tools[section - 1];
        if (Tabs.Contains(tab)) tab = CreateLiveTab(section);
        Tabs.Add(tab);
        SelectTab(tab);
        return tab.Session!;
    }

    [RelayCommand]
    private void NewLiveTab(string? section)
    {
        if (CanChangePage && int.TryParse(section, out var index) && index is SchemaExplorerTab or DocumentsTab)
            OpenLiveTab(index);
    }
}
