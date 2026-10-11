namespace Darkraise.Imaging.Documents;

public readonly record struct GuideId(uint Value);

public enum GuideOrientation : byte
{
    Horizontal,
    Vertical,
}

public sealed record Guide(GuideId Id, GuideOrientation Orientation, double Position); // document-space px
