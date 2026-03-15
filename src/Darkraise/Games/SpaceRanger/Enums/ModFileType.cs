using System.ComponentModel;

namespace Darkraise.Games.SpaceRanger.Enums;

/// <summary>
/// Type of file in a Space Rangers mod.
/// </summary>
public enum ModFileType
{
    [Description("Other files")]
    Misc = -1,

    [Description("ModuleInfo.txt")]
    ModuleInfo = 1,

    [Description("Russian Lang.dat")]
    RusLangDat,

    [Description("Russian Lang.txt")]
    RusLangTxt,

    [Description("English Lang.dat")]
    EngLangDat,

    [Description("English Lang.txt")]
    EngLangTxt,

    [Description("Robots folder")]
    Robots,

    [Description("Main.dat")]
    MainDat,

    [Description("Main.txt")]
    MainTxt,

    [Description("CacheData.dat")]
    CacheDataDat,

    [Description("CacheData.txt")]
    CacheDataTxt,

    [Description("Scripts")]
    Scripts,

    [Description("Assets (images)")]
    Assets,

    [Description("Matrix folder")]
    Matrix,

    [Description("Pkg")]
    Pkg,
}
