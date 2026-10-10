using System.Collections.Generic;

namespace Darkraise.Text.Structured.Models;

public class ParseData
{
    public int StartIndex { get; set; }
    public int Length { get; set; }
    public int Level { get; set; }
    public ParseData? Parent { get; set; }
    public List<ParseData> Children { get; set; }

    // Always set by StructuredTextReader.ReadFromText.
    public string Content { get; set; } = null!;

    //public StringBuilder ContentBuilder { get; set; }
    public ParseData()
    {
        Children = [];
        //ContentBuilder = new StringBuilder();
    }
}
