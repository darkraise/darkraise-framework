using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor;

public sealed record DocumentStatus(SizeI Size, ColorDepth Depth, ColorProfileId Profile);

/// <summary>
/// What the editor has to say on a host's status line: its message, the canvas zoom and the active
/// document's summary (editor spec §3.2, §10.7). Every write raises its property, even an unchanged one:
/// a host mirrors these writes in order into a line it also writes itself, so an editor message repeated
/// after one of the host's must still reach that line.
/// </summary>
public sealed class EditorStatus : ObservableObject
{
    private string _message = "";
    private double _zoomPercent = 100;
    private DocumentStatus? _document;

    public string Message
    {
        get => _message;
        set
        {
            _message = value ?? "";
            Raise();
        }
    }

    public double ZoomPercent
    {
        get => _zoomPercent;
        set
        {
            _zoomPercent = value;
            Raise();
        }
    }

    public DocumentStatus? Document
    {
        get => _document;
        set
        {
            _document = value;
            Raise();
        }
    }
}
