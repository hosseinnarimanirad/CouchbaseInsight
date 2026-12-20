using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CouchbaseInsight.Services;
using CouchbaseInsight.ViewModels;
using Microsoft.Win32;

namespace CouchbaseInsight;

public partial class MainWindow
{
    private readonly ProjectStore _projects;
    private readonly Func<WorkspaceProject, MainViewModel> _createWorkspace;
    private bool _changingProject;
    private const string ProjectArchiveFilter = "CouchbaseInsight project (*.cbiproject)|*.cbiproject";

    private void RefreshProjectPicker()
    {
        ProjectPicker.ItemsSource = _projects.Projects.ToArray();
        ProjectPicker.SelectedItem = _projects.ActiveProject;
        DeleteProjectItem.IsEnabled = _projects.ActiveProject.Id != Guid.Empty;
    }

    private async void ProjectPicker_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProjectPicker.SelectedItem is WorkspaceProject project && project.Id != _projects.ActiveProject.Id)
            await SwitchProjectAsync(project, () => _projects.Select(project.Id));
    }

    private async void NewProject_OnClick(object sender, RoutedEventArgs e)
    {
        if (_changingProject || DataContext is not MainViewModel { IsBusy: false }) return;

        var dialog = new ProjectNameWindow(_projects.Projects) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        var project = new WorkspaceProject(Guid.NewGuid(), dialog.ProjectName);
        await SwitchProjectAsync(project, () => _projects.CreateAndSelect(project));
    }

    private void RenameProject_OnClick(object sender, RoutedEventArgs e)
    {
        if (_changingProject || DataContext is not MainViewModel { IsBusy: false }) return;

        var project = _projects.ActiveProject;
        var dialog = new ProjectNameWindow(_projects.Projects, project) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.ProjectName == project.Name) return;

        try
        {
            _projects.Rename(project.Id, dialog.ProjectName);
            RefreshProjectPicker();
        }
        catch (Exception ex)
        {
            ShowProjectError(ExceptionReport.Summarize(ex));
        }
    }

    private void TransferProject_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private async void DeleteProject_OnClick(object sender, RoutedEventArgs e)
    {
        if (_changingProject || DataContext is not MainViewModel { IsBusy: false } current) return;
        var project = _projects.ActiveProject;
        if (project.Id == Guid.Empty) return;
        var answer = PromptWindow.Ask("Delete project",
            $"Permanently delete '{project.Name}' from this computer?\n\n" +
            (current.HasUnsavedPages ? "Your unsaved query edits will also be lost.\n\n" : "") +
            "This removes its saved connections, passwords, queries, catalog, and all files in its project folder. " +
            "Documents on Couchbase servers are unaffected.",
            "Delete", destructive: true, owner: this);
        if (answer != PromptWindow.Choice.Accept) return;

        string? warning = null;
        var fallback = _projects.Projects.First(item => item.Id == Guid.Empty);
        await SwitchProjectAsync(fallback, () => warning = _projects.Delete(project, new WindowsCredentialStore()),
            discardConfirmed: true);
        if (warning is not null) ShowProjectError(warning);
    }

    private async void ExportProject_OnClick(object sender, RoutedEventArgs e)
    {
        if (_changingProject || DataContext is not MainViewModel { IsBusy: false }) return;

        var selection = new ProjectSelectionWindow(_projects.Projects, _projects.ActiveProject.Id) { Owner = this };
        if (selection.ShowDialog() != true) return;
        var projects = selection.SelectedProjects;
        var fileName = projects.Length == 1
            ? "Project - " + string.Join("_", projects[0].Name.Split(Path.GetInvalidFileNameChars()))
            : "CouchbaseInsight projects";
        var file = new SaveFileDialog
        {
            Title = "Export projects",
            FileName = fileName,
            Filter = ProjectArchiveFilter,
            DefaultExt = ProjectArchive.Extension
        };
        if (file.ShowDialog(this) != true) return;

        var dialog = new ProjectArchivePasswordWindow(export: true) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var password = dialog.ArchivePassword;
        var path = file.FileName;
        await TransferProjectAsync(() =>
        {
            new ProjectArchive(_projects, new WindowsCredentialStore()).Export(projects, path, password);
            return projects.Length == 1 ? $"Exported '{projects[0].Name}'." : $"Exported {projects.Length} projects.";
        }, exportPath: path);
    }

    private async void ImportProject_OnClick(object sender, RoutedEventArgs e)
    {
        if (_changingProject || DataContext is not MainViewModel { IsBusy: false }) return;

        var file = new OpenFileDialog { Title = "Import projects", Filter = ProjectArchiveFilter };
        if (file.ShowDialog(this) != true) return;

        var dialog = new ProjectArchivePasswordWindow(export: false) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var password = dialog.ArchivePassword;
        var path = file.FileName;
        await TransferProjectAsync(() =>
        {
            var archive = new ProjectArchive(_projects, new WindowsCredentialStore());
            var imported = archive.Import(path, password, available =>
                Dispatcher.Invoke(() => SelectProjectsToImport(available)));
            if (imported.Count == 0) return null;
            return imported.Count == 1 ? $"Imported '{imported[0].Name}'." :
                $"Imported {imported.Count} projects. Open them from the project picker.";
        });
    }

    private WorkspaceProject[] SelectProjectsToImport(IReadOnlyList<WorkspaceProject> available)
    {
        Mouse.OverrideCursor = null;
        IsEnabled = true;
        try
        {
            var selection = new ProjectSelectionWindow(available) { Owner = this };
            return selection.ShowDialog() == true ? selection.SelectedProjects : [];
        }
        finally
        {
            IsEnabled = false;
            Mouse.OverrideCursor = Cursors.Wait;
        }
    }

    private async Task TransferProjectAsync(Func<string?> transfer, string? exportPath = null)
    {
        _changingProject = true;
        IsEnabled = false;
        var previousCursor = Mouse.OverrideCursor;
        Mouse.OverrideCursor = Cursors.Wait;
        string? message = null;
        string? error = null;
        try { message = await Task.Run(transfer); }
        catch (Exception ex) { error = ExceptionReport.Summarize(ex); }
        finally
        {
            RefreshProjectPicker();
            Mouse.OverrideCursor = previousCursor;
            IsEnabled = true;
            _changingProject = false;
        }

        if (error is not null) ShowProjectError(error);
        else if (exportPath != null) PromptWindow.ExportCompleted(exportPath, message);
        else if (message is not null)
            PromptWindow.Notify(this, "Projects", message);
    }

    private async Task SwitchProjectAsync(WorkspaceProject project, Action activate, bool discardConfirmed = false)
    {
        if (_changingProject || DataContext is not MainViewModel current) return;

        string? error = null;
        _changingProject = true;
        try
        {
            ProjectPicker.SelectedItem = _projects.ActiveProject;
            if (current.IsBusy || (!discardConfirmed && !current.ConfirmClose())) return;

            IsEnabled = false;
            if (!discardConfirmed) CaptureLayout(current);
            var next = _createWorkspace(project);
            if (current.IsConnected) await current.DisconnectProjectAsync();

            activate();
            DataContext = next;
        }
        catch (Exception ex)
        {
            error = ExceptionReport.Summarize(ex);
        }
        finally
        {
            RefreshProjectPicker();
            IsEnabled = true;
            _changingProject = false;
        }

        if (error is not null) ShowProjectError(error);
    }

    private void ShowProjectError(string message) =>
        PromptWindow.Notify(this, "Projects", message, error: true);
}
