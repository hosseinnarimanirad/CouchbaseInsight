using System.Windows;
using CouchbaseInsight.Services;

namespace CouchbaseInsight;

public partial class NewProjectWindow : Window
{
    private readonly IEnumerable<WorkspaceProject> _projects;

    internal NewProjectWindow(IEnumerable<WorkspaceProject> projects)
    {
        _projects = projects;
        InitializeComponent();
        NameBox.MaxLength = ProjectStore.MaxNameLength;
    }

    internal string ProjectName => NameBox.Text.Trim();

    private void Create_OnClick(object sender, RoutedEventArgs e)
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
