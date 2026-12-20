using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CouchbaseInsight.ViewModels;

namespace CouchbaseInsight.Views;

public partial class VariablesView : UserControl
{
    public VariablesView() => InitializeComponent();

    public event Action<string>? VariableChosen;

    private void VariableMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox list && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(list, source) is ListBoxItem { IsSelected: true, Content: QueryVariable item })
            SelectName(list, item, focus: true);
    }

    private void SelectionChangedHandler(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: QueryVariable item } list) return;
        list.ScrollIntoView(item);
        // Keep arrow navigation in the strip and leave focus in SQL for editor-driven selection.
        if (Mouse.LeftButton != MouseButtonState.Pressed)
            SelectName(list, item, focus: false);
    }

    private void SelectName(ListBox list, QueryVariable item, bool focus)
    {
        var navigate = focus || list.IsKeyboardFocusWithin;
        Dispatcher.InvokeAsync(() =>
        {
            if (list.SelectedItem != item || !item.Active ||
                VariableEditors.ItemContainerGenerator.ContainerFromItem(item) is not ContentPresenter presenter ||
                VariableEditors.ItemTemplate.FindName("VariableName", presenter) is not TextBox box) return;
            if (focus) box.Focus();
            box.SelectAll();
            if (navigate) VariableChosen?.Invoke(item.ReferenceName);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
