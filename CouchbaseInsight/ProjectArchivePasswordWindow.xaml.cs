using System.Windows;

namespace CouchbaseInsight;

public partial class ProjectArchivePasswordWindow : Window
{
    private readonly bool _export;

    internal ProjectArchivePasswordWindow(bool export)
    {
        _export = export;
        InitializeComponent();
        Title = export ? "Encrypt project archive" : "Unlock project archive";
        Prompt.Text = export
            ? "The archive includes saved connection passwords. Set the password required to import it."
            : "Enter the password set when the project was exported.";
        Confirmation.Visibility = export ? Visibility.Visible : Visibility.Collapsed;
        ConfirmButton.Content = export ? "Export" : "Import";
    }

    internal string ArchivePassword { get; private set; } = "";

    private void Confirm_OnClick(object sender, RoutedEventArgs e)
    {
        var password = ArchivePasswordBox.Password;
        if (string.IsNullOrWhiteSpace(password))
        {
            ErrorText.Text = "Enter an archive password.";
            ErrorText.Visibility = Visibility.Visible;
            ArchivePasswordBox.Focus();
            return;
        }
        if (_export && !string.Equals(password, ConfirmPasswordBox.Password, StringComparison.Ordinal))
        {
            ErrorText.Text = "The passwords do not match.";
            ErrorText.Visibility = Visibility.Visible;
            ConfirmPasswordBox.Focus();
            return;
        }

        ArchivePassword = password;
        ArchivePasswordBox.Clear();
        ConfirmPasswordBox.Clear();
        DialogResult = true;
    }
}
