using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor;

public sealed record DocumentStatus(SizeI Size, ColorDepth Depth, ColorProfileId Profile);

/// <summary>
/// What the editor has to say on a host's status line: its message, the canvas zoom, the active
/// document's summary (editor spec §3.2, §10.7), and the active tool's hint for the modifier keys held now
/// (redesign spec §5.5). Every write raises its property, even an unchanged one: a host mirrors these writes in
/// order into a line it also writes itself, so an editor message repeated after one of the host's must still
/// reach that line.
/// </summary>
public sealed class EditorStatus : ObservableObject
{
    private string _message = "";
    private double _zoomPercent = 100;
    private DocumentStatus? _document;
    private string _hint = "";
    private KeyModifiers _modifiers;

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

    /// <summary>What the next press or drag on the canvas does with <see cref="Modifiers"/> held. Empty when the
    /// driving tool has nothing to say.</summary>
    public string Hint
    {
        get => _hint;
        set
        {
            _hint = value ?? "";
            Raise();
        }
    }

    /// <summary>The Shift, Ctrl and Alt keys held at the last input the canvas saw.</summary>
    public KeyModifiers Modifiers
    {
        get => _modifiers;
        set
        {
            _modifiers = value;
            Raise();
        }
    }
}
