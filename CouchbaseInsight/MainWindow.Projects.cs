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

    private async void ExportProject_OnClick(object sender, RoutedEventArgs e)
    {
        if (_changingProject || DataContext is not MainViewModel { IsBusy: false }) return;

        var project = _projects.ActiveProject;
        var fileName = string.Join("_", project.Name.Split(Path.GetInvalidFileNameChars()));
        var file = new SaveFileDialog
        {
            Title = "Export project",
            FileName = "Project - " + fileName,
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
            new ProjectArchive(_projects, new WindowsCredentialStore()).Export(project, path, password);
            return $"Exported '{project.Name}'.";
        });
    }

    private async void ImportProject_OnClick(object sender, RoutedEventArgs e)
    {
        if (_changingProject || DataContext is not MainViewModel { IsBusy: false }) return;

        var file = new OpenFileDialog { Title = "Import project", Filter = ProjectArchiveFilter };
        if (file.ShowDialog(this) != true) return;

        var dialog = new ProjectArchivePasswordWindow(export: false) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var password = dialog.ArchivePassword;
        var path = file.FileName;
        await TransferProjectAsync(() =>
        {
            var imported = new ProjectArchive(_projects, new WindowsCredentialStore()).Import(path, password);
            return $"Imported '{imported.Name}'. You can open it from the project picker.";
        });
    }

    private async Task TransferProjectAsync(Func<string> transfer)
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
        else MessageBox.Show(this, message, "Projects", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async Task SwitchProjectAsync(WorkspaceProject project, Action activate)
    {
        if (_changingProject || DataContext is not MainViewModel current) return;

        string? error = null;
        _changingProject = true;
        try
        {
            ProjectPicker.SelectedItem = _projects.ActiveProject;
            if (current.IsBusy || !current.ConfirmClose()) return;

            IsEnabled = false;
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
        MessageBox.Show(this, message, "Projects", MessageBoxButton.OK, MessageBoxImage.Warning);
}
