using System.Windows;
using System.Windows.Controls;
using CouchbaseInsight.Services;

namespace CouchbaseInsight;

public partial class ProjectSelectionWindow : Window
{
    internal WorkspaceProject[] SelectedProjects { get; private set; } = [];

    internal ProjectSelectionWindow(IEnumerable<WorkspaceProject> projects, Guid? activeProjectId = null)
    {
        InitializeComponent();
        if (activeProjectId is null)
        {
            Title = "Import projects";
            Heading.Text = "Projects to import";
            NextButton.Content = "Import";
        }
        foreach (var project in projects)
        {
            var item = new CheckBox
            {
                Tag = project,
                Content = new TextBlock { Text = project.Name, TextWrapping = TextWrapping.Wrap, MaxWidth = 300 },
                IsChecked = activeProjectId is null || project.Id == activeProjectId,
                Margin = new Thickness(4, 6, 4, 6)
            };
            item.Click += (_, _) => UpdateSelection();
            ProjectList.Children.Add(item);
        }
        UpdateSelection();
    }

    private void SelectAll_OnClick(object sender, RoutedEventArgs e)
    {
        foreach (CheckBox item in ProjectList.Children) item.IsChecked = SelectAll.IsChecked;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        SelectedProjects = ProjectList.Children.Cast<CheckBox>().Where(item => item.IsChecked == true)
            .Select(item => (WorkspaceProject)item.Tag).ToArray();
        SelectAll.IsChecked = SelectedProjects.Length == ProjectList.Children.Count;
        NextButton.IsEnabled = SelectedProjects.Length > 0;
        SelectionCount.Text = $"{SelectedProjects.Length} of {ProjectList.Children.Count} selected";
    }

    private void Next_OnClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
