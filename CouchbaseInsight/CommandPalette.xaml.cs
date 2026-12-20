using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CouchbaseInsight;

internal record PaletteAction(string Title, Action Run, string Keys = "");

public partial class CommandPalette : Window
{
    private readonly List<PaletteAction> _actions;
    internal CommandPalette(List<PaletteAction> actions)
    {
        _actions = actions;
        InitializeComponent();
        Filter();
        Loaded += (_, _) => Search.Focus();
    }

    internal PaletteAction? Choice { get; private set; }

    private void Filter()
    {
        if (Results == null) return;
        var terms = Search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Results.ItemsSource = _actions.Where(a => terms.All(t =>
            (a.Title + " " + a.Keys).Contains(t, StringComparison.OrdinalIgnoreCase))).ToArray();
        Results.SelectedIndex = Results.Items.Count > 0 ? 0 : -1;
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => Filter();

    private void Choose_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PaletteAction action })
        {
            Choice = action;
            DialogResult = true;
        }
    }

    private void Palette_Key(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) DialogResult = false;
        else if (e.Key == Key.Enter && Results.SelectedItem is PaletteAction action)
        {
            Choice = action;
            DialogResult = true;
        }
        else if (e.Key is Key.Up or Key.Down && Results.Items.Count > 0)
        {
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Results.Items.Count - 1);
            Results.ScrollIntoView(Results.SelectedItem);
        }
        else return;
        e.Handled = true;
    }
}
