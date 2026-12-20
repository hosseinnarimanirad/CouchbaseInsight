using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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

    internal static void ExportCompleted(string path, string? summary = null)
    {
        var owner = Application.Current.MainWindow;
        if (owner?.IsVisible != true) return;
        var message = $"{summary ?? "File saved successfully."}\n\n{path}";
        var dialog = new PromptWindow("Export complete", message, "Open file", "Open folder", false, false, false)
        {
            Owner = owner
        };
        dialog.Cancel.Content = "Close";
        dialog.ShowDialog();
        if (dialog._choice == Choice.Cancel) return;

        try
        {
            using var process = Process.Start(ExportTarget(path, dialog._choice == Choice.Alternative));
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Notify(owner, "Could not open export", $"The export was saved to {path}\n\n{ex.Message}", error: true);
        }
    }

    internal static ProcessStartInfo ExportTarget(string path, bool folder)
    {
        var file = Path.GetFullPath(path);
        if (folder) return new ProcessStartInfo(Path.GetDirectoryName(file)!) { UseShellExecute = true };
        // Save As accepts arbitrary extensions. Never launch an executable as an export.
        if (Path.GetExtension(file).ToLowerInvariant() is not (".json" or ".csv" or ".cbiproject"))
            return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe"))
            {
                ArgumentList = { file }
            };
        return new ProcessStartInfo(file) { UseShellExecute = true, Verb = "open" };
    }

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
