namespace Darkraise.Graphics;

// The ways to put one picture on another that go by the alphas alone.
internal enum PorterDuff
{
    Clear,
    Source,
    Destination,
    DestinationOver,
    SourceIn,
    DestinationIn,
    SourceOut,
    DestinationOut,
    SourceAtop,
    DestinationAtop,
    Xor,
    Plus,
}
