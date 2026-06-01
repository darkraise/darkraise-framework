using Darkraise.Games.SpaceRanger.Enums;

namespace Darkraise.Games.SpaceRanger.ServiceModels;

/// <summary>
/// Represents a difference in a mod file.
/// </summary>
public class FileDiff
{
    public string FileName { get; set; } = string.Empty;
    public string OldFilePath { get; set; } = string.Empty;
    public string NewFilePath { get; set; } = string.Empty;
    public ModFileType FileType { get; set; }
    public DiffType DiffType { get; set; }
    public List<ItemDiff> DiffItems { get; set; } = [];

    public void AddDiff(string key, DiffType diffType, string newValue = "", string oldValue = "")
    {
        DiffItems.Add(
            new ItemDiff
            {
                Key = key,
                DiffType = diffType,
                OldValue = oldValue,
                NewValue = newValue,
            }
        );
    }
}
