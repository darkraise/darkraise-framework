namespace Darkraise.Win32UI.Graphics;

/// <summary>Wraps an unexpected D2D HRESULT surfaced by the retained-bitmap upload path. FX-01.</summary>
public sealed class DrawingBackendException : Exception
{
    public DrawingBackendException(int hresult, string message)
        : base(message)
    {
        HResult = hresult;
    }
}
