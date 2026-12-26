namespace Darkraise.Layout.Text;

/// <summary>The kind of line break after a UTF-16 unit of text.</summary>
public enum LineBreakKind : byte
{
    /// <summary>No break.</summary>
    None,

    /// <summary>A break may happen here.</summary>
    Allowed,

    /// <summary>A break must happen here: after a preserved newline.</summary>
    Mandatory,
}
