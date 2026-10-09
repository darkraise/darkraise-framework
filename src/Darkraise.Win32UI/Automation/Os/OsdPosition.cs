namespace Darkraise.Win32UI.Automation.Os;

/// <summary>Position of an on-screen display overlay.</summary>
public enum OsdPosition
{
    /// <summary>Top-left corner of the screen.</summary>
    TopLeft,

    /// <summary>Top-right corner of the screen.</summary>
    TopRight,

    /// <summary>Bottom-left corner of the screen.</summary>
    BottomLeft,

    /// <summary>Bottom-right corner of the screen.</summary>
    BottomRight,

    /// <summary>Center of the screen.</summary>
    Center,

    /// <summary>Custom position (set via separate parameters).</summary>
    Custom,
}
