using System.Windows.Media;
using CouchbaseInsight.Services;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace CouchbaseInsight.Views;

// Draw behind the text without changing the user's selection or the document's undo stack.
internal sealed class ReferenceHighlight : IBackgroundRenderer
{
    private readonly QueryTextEditor _editor;
    private QueryReferences? _index;
    private int? _hover;

    public ReferenceHighlight(QueryTextEditor editor)
    {
        _editor = editor;
        var view = editor.TextArea.TextView;
        editor.TextChanged += (_, _) => { _index = null; Refresh(); };
        editor.TextArea.Caret.PositionChanged += (_, _) => Refresh();
        view.MouseHoverStopped += (_, _) => Refresh();
        view.MouseHover += (_, e) =>
        {
            if (view.GetPositionFloor(e.GetPosition(view) + view.ScrollOffset) is { } position)
                Refresh(editor.Document.GetOffset(position.Location));
        };

        void Refresh(int? offset = null)
        {
            _hover = offset;
            view.InvalidateLayer(Layer);
        }
    }

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView view, DrawingContext drawingContext)
    {
        if (!view.VisualLinesValid || view.VisualLines.Count == 0) return;
        _index ??= new QueryReferences(_editor.Text);
        var spans = _hover is int offset ? _index.At(offset, false) : [];
        if (spans.Count == 0) spans = _index.At(_editor.CaretOffset, true);
        if (spans.Count == 0) return;

        var fill = (Brush)_editor.FindResource("Brush.Selected");
        var outline = new Pen((Brush)_editor.FindResource("Brush.Accent"), 1);
        var first = view.VisualLines[0].FirstDocumentLine.Offset;
        var last = view.VisualLines[^1].LastDocumentLine.EndOffset;
        foreach (var span in spans)
        {
            if (span.Offset < first) continue;
            if (span.Offset > last) break;
            var segment = new TextSegment { StartOffset = span.Offset, Length = span.Length };
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(view, segment))
                drawingContext.DrawRoundedRectangle(fill, outline, rect, 2, 2);
        }
    }
}
