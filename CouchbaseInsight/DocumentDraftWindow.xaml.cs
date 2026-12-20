using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace CouchbaseInsight;

public partial class DocumentDraftWindow : Window
{
    private readonly Func<string, JsonElement, Task<string?>> _save;
    private bool _saving;

    internal DocumentDraftWindow(string title, string target, string json, Func<string, JsonElement, Task<string?>> save, Action cancel)
    {
        InitializeComponent();
        _save = save;
        CancelButton.Click += (_, _) =>
        {
            if (_saving) cancel();
        };
        Title = title;
        TargetText.Text = target;
        BodyEditor.Text = json;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_saving) e.Cancel = true;
    }

    private async void Save_OnClick(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        var key = KeyBox.Text;
        if (key.Length == 0 || Encoding.UTF8.GetByteCount(key) > 250)
        {
            ShowError("Enter a document ID between 1 and 250 UTF-8 bytes.");
            KeyBox.Focus();
            return;
        }

        JsonElement document;
        try
        {
            using var parsed = JsonDocument.Parse(BodyEditor.Text);
            document = parsed.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            ShowError(ex.Message);
            BodyEditor.Focus();
            return;
        }

        ErrorText.Visibility = Visibility.Collapsed;
        SetSaving(true);
        string? error;
        try
        {
            error = await _save(key, document);
        }
        finally
        {
            SetSaving(false);
        }

        if (error is null) DialogResult = true;
        else ShowError(error);
    }

    private void SetSaving(bool saving)
    {
        _saving = saving;
        KeyBox.IsReadOnly = saving;
        BodyEditor.IsReadOnly = saving;
        CancelButton.IsCancel = !saving;
        CancelButton.Content = saving ? "Cancel request" : "Cancel";
        SaveButton.IsEnabled = !saving;
        SaveButton.Content = saving ? "Creating…" : "Create";
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
