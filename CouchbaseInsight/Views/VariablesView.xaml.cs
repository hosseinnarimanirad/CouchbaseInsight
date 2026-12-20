using System.Windows.Controls;

namespace CouchbaseInsight.Views;

public partial class VariablesView : UserControl
{
    public VariablesView() => InitializeComponent();

    private void SelectionChangedHandler(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } item } list) list.ScrollIntoView(item);
    }
}
