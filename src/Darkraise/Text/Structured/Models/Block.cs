using System.Collections.Generic;

namespace Darkraise.Text.Structured.Models;

public class Block(string name, string content, int level, Block? parent = null)
{
    public string Name { get; } = name;
    public Block? Parent { get; } = parent;
    public List<Block> Children { get; } = [];
    public string Content { get; } = content;
    public int Level { get; } = level;
    public bool IsRoot { get; }
    public bool HasContent { get; }
    public bool HasChildren { get; }
}
