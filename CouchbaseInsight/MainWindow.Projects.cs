using System.Windows;
using System.Windows.Controls;
using CouchbaseInsight.Services;
using CouchbaseInsight.ViewModels;

namespace CouchbaseInsight;

public partial class MainWindow
{
    private readonly ProjectStore _projects;
    private readonly Func<WorkspaceProject, MainViewModel> _createWorkspace;
    private bool _changingProject;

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
