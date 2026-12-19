using System.Windows;
using CouchbaseInsight.Services;

namespace CouchbaseInsight;

public partial class ProjectNameWindow : Window
{
    private readonly IEnumerable<WorkspaceProject> _projects;

    internal ProjectNameWindow(IEnumerable<WorkspaceProject> projects, WorkspaceProject? project = null)
    {
        _projects = projects.Where(other => other.Id != project?.Id);
        InitializeComponent();
        NameBox.MaxLength = ProjectStore.MaxNameLength;
        if (project is not null)
        {
            Title = "Rename project";
            ConfirmButton.Content = "Rename";
            NameBox.Text = project.Name;
            NameBox.SelectAll();
        }
    }

    internal string ProjectName => NameBox.Text.Trim();

    private void Confirm_OnClick(object sender, RoutedEventArgs e)
    {
        if (ProjectStore.NameError(ProjectName, _projects) is { } error)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            NameBox.Focus();
            return;
        }

        DialogResult = true;
    }
}
