namespace Darkraise.Imaging.Color;

/// <summary>The device class an ICC profile declares in its header.</summary>
public enum ProfileClass
{
    /// <summary>A scanner or camera (<c>scnr</c>).</summary>
    Input,

    /// <summary>A display (<c>mntr</c>).</summary>
    Display,

    /// <summary>A printer or press (<c>prtr</c>).</summary>
    Output,

    /// <summary>A colour space that belongs to no device (<c>spac</c>).</summary>
    ColorSpace,
}
