using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CouchbaseInsight.Services;
using CouchbaseInsight.ViewModels;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace CouchbaseInsight.Views;

/// <summary>One AvalonEdit surface, a separate document and undo stack per open page.</summary>
public sealed class QueryTextEditor : TextEditor
{
    private readonly ConditionalWeakTable<QueryEditorViewModel, TextDocument> _documents = new();
    private QueryEditorViewModel? _editor;
    private bool _syncing;
    private CompletionWindow? _completion;

    public QueryTextEditor()
    {
        TextArea.TextView.BackgroundRenderers.Add(new ReferenceHighlight(this));
        TextArea.TextEntered += OnTextEntered;
        TextArea.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None && SelectionLength == 0)
                SelectVariableAt(e.GetPosition(TextArea.TextView));
        };
        Unloaded += (_, _) => _completion?.Close();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None && !IsReadOnly)
            {
                e.Handled = true;
                _completion?.Close();
                if (!e.IsRepeat) RenameAlias();
                return;
            }
            // Let the workspace handle Run, Save, switching tabs and other shortcuts.
            if (e.Key == Key.F5 || Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                _completion?.Close();
        };
        DataContextChanged += (_, e) => Bind(e.NewValue as QueryEditorViewModel);
        TextChanged += (_, _) =>
        {
            if (_syncing || _editor == null) return;
            _syncing = true;
            try { _editor.Statement = Document.Text; }
            finally { _syncing = false; }
        };
        TextArea.Caret.PositionChanged += (_, _) =>
        {
            if (!_syncing && _editor != null) _editor.CaretOffset = CaretOffset;
        };
    }

    private void RenameAlias()
    {
        var document = Document;
        var sql = document.Text;
        var caret = CaretOffset;
        var alias = new QueryReferences(sql).AliasAt(caret);
        if (alias == null) return;

        var dialog = new AliasNameWindow(alias) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || IsReadOnly || Document != document || document.Text != sql) return;

        var name = dialog.NewName;
        var newCaret = caret;
        using (document.RunUpdate())
        {
            foreach (var span in alias.Positions.AsEnumerable().Reverse())
            {
                var replacement = sql[span.Offset] == '`' ? SqlText.Identifier(name) : name;
                if (span.Offset + span.Length <= caret) newCaret += replacement.Length - span.Length;
                else if (span.Offset < caret) newCaret = span.Offset + Math.Min(caret - span.Offset, replacement.Length);
                document.Replace(span.Offset, span.Length, replacement, OffsetChangeMappingType.CharacterReplace);
            }
        }
        Select(newCaret, 0);
        ScrollToCaret();
    }

    internal void SelectVariableAt(Point point)
    {
        var view = TextArea.TextView;
        if (_editor == null || !new Rect(view.RenderSize).Contains(point) ||
            view.GetPositionFloor(point + view.ScrollOffset) is not { } position) return;
        var offset = Document.GetOffset(position.Location);
        foreach (var reference in QueryParameters.References(Document.Text))
        {
            if (reference.Offset > offset) return;
            if (offset > reference.Offset + reference.Name.Length) continue;
            _editor.ShowVariable(reference.Name);
            return;
        }
    }

    private void RenameReferences(QueryVariable item, string before, int[] offsets)
    {
        if (_editor == null) return;
        var undo = Document.UndoStack;
        if (undo.LastGroupDescriptor == item) undo.StartContinuedUndoGroup(item);
        else undo.StartUndoGroup(item);
        try
        {
            using (Document.RunUpdate())
            {
                undo.Push(new RenameEdit(_editor, item, before, item.Name));
                foreach (var offset in offsets)
                    Document.Replace(offset, before.Length, item.Name, OffsetChangeMappingType.CharacterReplace);
            }
        }
        finally { undo.EndUndoGroup(); }
    }

    private sealed class RenameEdit(QueryEditorViewModel editor, QueryVariable item, string before, string after)
        : IUndoableOperation
    {
        public void Undo() => editor.RestoreVariableName(item, after, before);
        public void Redo() => editor.RestoreVariableName(item, before, after);
    }

    private void OnTextEntered(object sender, TextCompositionEventArgs e)
    {
        if (_syncing || IsReadOnly || _editor == null) return;
        if (_completion != null && e.Text.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            _completion.Close();
        if (e.Text != "$" || string.IsNullOrWhiteSpace(_editor.Variables) ||
            !QueryParameters.IsParameterStart(Document.Text, CaretOffset - 1)) return;

        Dictionary<string, JsonElement> values;
        try { values = QueryParameters.Parse(_editor.Variables); }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            // Editing incomplete JSON must not interrupt typing. Run provides validation.
            return;
        }
        if (values.Count == 0) return;

        // Start after '$'. AvalonEdit replaces just the typed prefix and keeps its undo history.
        var popup = new CompletionWindow(TextArea) { Width = 260, MaxHeight = 240 };
        _completion = popup;
        popup.SetResourceReference(BackgroundProperty, "Brush.Surface");
        popup.SetResourceReference(ForegroundProperty, "Brush.Text");
        popup.SetResourceReference(BorderBrushProperty, "Brush.Border");
        var list = popup.CompletionList;
        list.IsFiltering = true;
        foreach (var (name, value) in values)
            list.CompletionData.Add(new VariableCompletion(name, value.ValueKind));

        list.PreviewMouseDown += (_, args) =>
        {
            if (args.ChangedButton == MouseButton.Left && args.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(list.ListBox, source) is ListBoxItem { DataContext: VariableCompletion item })
            {
                args.Handled = true;
                list.SelectedItem = item;
                list.RequestInsertion(args);
            }
        };
        popup.Closed += (_, _) => { if (_completion == popup) _completion = null; };
        popup.Show();
        list.ListBox.SetResourceReference(BackgroundProperty, "Brush.Surface");
        list.ListBox.SetResourceReference(ForegroundProperty, "Brush.Text");
        list.ListBox.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "EntryItem");
        list.SelectedItem = list.CompletionData[0];
    }

    private sealed class VariableCompletion(string name, JsonValueKind kind) : ICompletionData
    {
        public string Text => name;
        public object Content => "$" + name;
        public object Description => kind is JsonValueKind.True or JsonValueKind.False ? "Boolean" : kind.ToString();
        public ImageSource? Image => null;
        public double Priority => 0;

        public void Complete(TextArea textArea, ISegment segment, EventArgs e) =>
            textArea.Document.Replace(segment.Offset, segment.Length, name);
    }

    private void Bind(QueryEditorViewModel? editor)
    {
        _completion?.Close();
        if (_editor != null)
        {
            _editor.PropertyChanged -= OnEditorChanged;
            _editor.ReferencesRenamed -= RenameReferences;
        }
        _editor = editor;
        if (editor == null) return;
        _syncing = true;
        try
        {
            Document = _documents.GetValue(editor, e => new TextDocument(e.Statement));
            if (Document.Text != editor.Statement) Document.Text = editor.Statement;
            CaretOffset = Math.Clamp(editor.CaretOffset, 0, Document.TextLength);
            editor.PropertyChanged += OnEditorChanged;
            editor.ReferencesRenamed += RenameReferences;
            Dispatcher.InvokeAsync(ScrollToCaret);
        }
        finally { _syncing = false; }
    }

    private void ScrollToCaret() => TextArea.Caret.BringCaretToView();

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_syncing || _editor == null) return;
        if (args.PropertyName is nameof(_editor.Variables) or nameof(_editor.Statement))
            _completion?.Close();
        _syncing = true;
        try
        {
            if (args.PropertyName == nameof(_editor.Statement) && _editor.Statement != Document.Text)
                Document.Text = _editor.Statement;
            if (args.PropertyName is nameof(_editor.CaretOffset) or nameof(_editor.Statement))
                CaretOffset = Math.Clamp(_editor.CaretOffset, 0, Document.TextLength);
        }
        finally { _syncing = false; }
    }
}
