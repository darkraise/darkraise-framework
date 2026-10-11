namespace Darkraise.Imaging.Documents;

public readonly record struct LayerId(uint Value)
{
    public static readonly LayerId Root = new(0); // implicit non-user-visible root
}

[System.Flags]
public enum LayerLocks : byte
{
    None = 0,
    Transparency = 1,
    Pixels = 2,
    Position = 4,
    All = 7,
}
