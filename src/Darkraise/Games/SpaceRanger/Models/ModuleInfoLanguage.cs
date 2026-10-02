namespace Darkraise.Games.SpaceRanger.Models;

/// <summary>
/// One metadata language beyond the two SRHD defines (unsuffixed Russian and <c>Eng</c>), stored under
/// <c>Section&lt;Code&gt;</c>, <c>SmallDescription&lt;Code&gt;</c> and repeated
/// <c>FullDescription&lt;Code&gt;</c> keys.
/// </summary>
public sealed class ModuleInfoLanguage
{
    public string Section { get; set; } = string.Empty;
    public string SmallDescription { get; set; } = string.Empty;
    public List<string> FullDescription { get; set; } = [];

    public bool IsEmpty => string.IsNullOrEmpty(Section) && string.IsNullOrEmpty(SmallDescription) && FullDescription.Count == 0;
}
