using System.Windows;

namespace CouchbaseInsight;

public partial class UnsavedQueryWindow : Window
{
    internal enum Decision { Cancel, Save, Discard }
    internal Decision Choice { get; private set; } = Decision.Cancel;

    internal UnsavedQueryWindow(string path, bool canSave)
    {
        InitializeComponent();
        QueryPath.Text = path;
        QueryPath.ToolTip = path;
        if (!canSave)
        {
            SaveButton.IsEnabled = false;
            System.Windows.Input.FocusManager.SetFocusedElement(this, CancelButton);
            Explanation.Text = "To save, cancel and check that a connection is selected and the statement is not empty. Discarding loses your changes.";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Choice = Decision.Save;
        Close();
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        Choice = Decision.Discard;
        Close();
    }
}
