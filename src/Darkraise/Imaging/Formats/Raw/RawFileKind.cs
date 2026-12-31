namespace Darkraise.Imaging.Formats.Raw;

/// <summary>The camera raw formats recognised by content. Recognised does not mean readable.</summary>
internal enum RawFileKind
{
    /// <summary>Not a camera raw file.</summary>
    None,
    Dng,
    CanonCr2,
    CanonCr3,
    CanonCrw,
    NikonNef,
    SonyArw,
    FujifilmRaf,
    OlympusOrf,
    PanasonicRw2,
    PentaxPef,
    SamsungSrw,
    PhaseOneIiq,
    HasselbladFff,
    MinoltaMrw,
    SigmaX3f,
    KodakRaw,
    LeafMos,
    EpsonErf,

    /// <summary>A TIFF with a camera's name, a raw file's extension and no format of its own above.</summary>
    OtherTiff,
}
