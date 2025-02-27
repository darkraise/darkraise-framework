using System.Collections.Generic;
using System.IO;
using Darkraise.Text.Structured.Models;

namespace Darkraise.Text.Structured;

public interface IStructuredTextReader
{
    IEnumerable<ParseData> ReadFromText(string content);
    IEnumerable<ParseData> ReadFromFile(string filePath);
    IEnumerable<ParseData> ReadFromStream(Stream stream);

    string GetBlockName(string blockContent);
    IEnumerable<string> SplitContentToLines(string blockContent);
}
