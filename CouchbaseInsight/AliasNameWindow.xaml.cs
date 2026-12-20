using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using CouchbaseInsight.Services;

namespace CouchbaseInsight;

public partial class AliasNameWindow : Window
{
    private static readonly HashSet<string> Keywords = LoadKeywords();
    private readonly QueryReferences.Group _alias;

    internal AliasNameWindow(QueryReferences.Group alias)
    {
        _alias = alias;
        InitializeComponent();
        var count = alias.Positions.Count - 1;
        Summary.Text = $"Rename {alias.Name} in its definition and {count} {(count == 1 ? "reference" : "references")}.";
        NameBox.Text = alias.Name;
        NameBox.SelectAll();
        ValidateName();
    }

    internal string NewName => NameBox.Text.Trim();

    private static HashSet<string> LoadKeywords()
    {
        using var stream = typeof(AliasNameWindow).Assembly.GetManifestResourceStream("CouchbaseInsight.Themes.N1ql.xshd")!;
        return XDocument.Load(stream).Descendants()
            .Where(node => node.Name.LocalName == "Word")
            .Select(node => node.Value)
            .Concat(["INSERT", "UPDATE", "DELETE", "MERGE", "UPSERT", "RETURNING", "CREATE", "DROP", "INDEX"])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private void NameChanged(object sender, TextChangedEventArgs e) => ValidateName();

    private void ValidateName()
    {
        var name = NewName;
        var error = name == _alias.Name ? null
            : !QueryParameters.NamePattern().IsMatch(name) ? "Start with a letter or underscore. Use letters, digits and underscores."
            : Keywords.Contains(name) ? "Choose a name other than a SQL++ keyword or built-in function."
            : _alias.IsTaken(name) ? "This name is already in use in this query scope."
            : null;
        ErrorText.Text = error;
        ErrorText.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        ConfirmButton.IsEnabled = error == null && name != _alias.Name;
    }

    private void Confirm_OnClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
