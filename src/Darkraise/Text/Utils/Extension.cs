using System;
using Darkraise.Text.Structured;
using Darkraise.Text.Structured.Models;

namespace Darkraise.Text.Utils;

internal static class Extension
{
    public static bool IsChildOf(this ParseData parseData, ParseData target)
    {
        return parseData.StartIndex > target.StartIndex
            && (parseData.StartIndex + parseData.Length) < (target.StartIndex + target.Length);
    }

    public static Block CreateBlock(this IStructuredTextReader reader, ParseData data)
    {
        //if (reader == null || data == null) return null;
        //var result = new Block
        //{
        //    Name = reader.GetBlockName(data.ContentBuilder.ToString()),
        //    Content = new List<string>(Parser.SplitContentToLines(data.ContentBuilder.ToString())),
        //    Level = data.Level,
        //    Parent = parent
        //};
        //result.Children = new List<IBlock>(data.Children.Select(pd => CreateFrom(pd, result)));
        //return result;
        throw new NotImplementedException();
    }
}
