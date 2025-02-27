using System.Collections.Generic;

namespace Darkraise.Text.IniBased.Core;

public abstract class IniCommentContainerBase
{
    public List<IniComment> Comments { get; set; } = [];
    public string InlineComment { get; set; }
    public int NumberOfBlankLines { get; set; }
}
