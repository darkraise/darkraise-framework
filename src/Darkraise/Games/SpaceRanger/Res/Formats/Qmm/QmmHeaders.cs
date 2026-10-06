namespace Darkraise.Games.SpaceRanger.Res.Formats.Qmm;

/// <summary>The header words of the <c>.qmm</c> versions the quest readers accept.</summary>
public static class QmmHeaders
{
    public const uint V6 = 0x423A35D6u;
    public const uint V7 = 0x423A35D7u;

    /// <summary>A version 7 that asks the player to keep old-TGE semantics.</summary>
    public const uint V7OldTge = 0x069F6BD7u;

    public static bool IsKnown(uint header) => header is V6 or V7 or V7OldTge;

    /// <summary>Version 7 files carry a major and minor version and a changelog string after the header.</summary>
    public static bool HasVersionBlock(uint header) => header is V7 or V7OldTge;
}
