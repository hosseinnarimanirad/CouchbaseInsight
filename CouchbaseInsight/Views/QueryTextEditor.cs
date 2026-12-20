using System.ComponentModel;
using System.Runtime.CompilerServices;
using CouchbaseInsight.ViewModels;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace CouchbaseInsight.Views;

/// <summary>One AvalonEdit surface, a separate document and undo stack per open page.</summary>
public sealed class QueryTextEditor : TextEditor
{
    private readonly ConditionalWeakTable<QueryEditorViewModel, TextDocument> _documents = new();
    private QueryEditorViewModel? _editor;
    private bool _syncing;

    public QueryTextEditor()
    {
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

    private void Bind(QueryEditorViewModel? editor)
    {
        if (_editor != null) _editor.PropertyChanged -= OnEditorChanged;
        _editor = editor;
        if (editor == null) return;
        _syncing = true;
        try
        {
            Document = _documents.GetValue(editor, e => new TextDocument(e.Statement));
            if (Document.Text != editor.Statement) Document.Text = editor.Statement;
            CaretOffset = Math.Clamp(editor.CaretOffset, 0, Document.TextLength);
            editor.PropertyChanged += OnEditorChanged;
            Dispatcher.InvokeAsync(ScrollToCaret);
        }
        finally { _syncing = false; }
    }

    private void ScrollToCaret() => TextArea.Caret.BringCaretToView();

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_syncing || _editor == null) return;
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
