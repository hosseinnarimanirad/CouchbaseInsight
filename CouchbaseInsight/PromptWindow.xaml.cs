using System.Windows;
using System.Windows.Input;

namespace CouchbaseInsight;

public partial class PromptWindow : Window
{
    internal enum Choice { Cancel, Accept, Alternative }
    private Choice _choice;

    private PromptWindow(string title, string message, string action, string? alternative,
        bool destructive, bool notice, bool error)
    {
        InitializeComponent();
        Title = title;
        Message.Text = message;
        Accept.Content = action;
        if (error) Message.SetResourceReference(ForegroundProperty, "Brush.Danger");
        if (alternative != null)
        {
            Alternative.Content = alternative;
            Alternative.Visibility = Visibility.Visible;
        }
        if (destructive)
            (alternative == null ? Accept : Alternative).SetResourceReference(StyleProperty, "Button.Danger");
        if (notice)
        {
            Cancel.Visibility = Visibility.Collapsed;
            Accept.IsCancel = true;
        }
        Accept.IsDefault = notice;
        Cancel.IsDefault = !notice;
        FocusManager.SetFocusedElement(this, notice ? Accept : Cancel);
    }

    internal static Choice Ask(string title, string message, string action, string? alternative = null,
        bool destructive = false, Window? owner = null)
    {
        var dialog = new PromptWindow(title, message, action, alternative, destructive, false, false)
        {
            Owner = owner ?? Application.Current.MainWindow
        };
        dialog.ShowDialog();
        return dialog._choice;
    }

    internal static void Notify(Window owner, string title, string message, bool error = false) =>
        new PromptWindow(title, message, "OK", null, false, true, error) { Owner = owner }.ShowDialog();

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        _choice = Choice.Accept;
        Close();
    }

    private void Alternative_Click(object sender, RoutedEventArgs e)
    {
        _choice = Choice.Alternative;
        Close();
    }
}
