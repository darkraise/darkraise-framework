namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>A correction that touches the samples of one area and no others.</summary>
internal abstract class AreaCorrection(RawArea area) : RawCorrection
{
    /// <summary>The samples touched, before the cut to a picture.</summary>
    public RawArea Area => area;
}
