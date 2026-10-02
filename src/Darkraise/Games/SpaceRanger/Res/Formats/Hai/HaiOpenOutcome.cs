namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

/// <summary><see cref="HaiSource"/>'s admission result. <see cref="Changed"/> is only ever returned by
/// <see cref="HaiSource.Reopen"/>.</summary>
public enum HaiOpenOutcome
{
    Ok,
    NotHai,
    MalformedHeader,
    FrameTooLarge,
    PaletteTooLarge,
    TooManyFrames,
    Io,
    Changed,
}
