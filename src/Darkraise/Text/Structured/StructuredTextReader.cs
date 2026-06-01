using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Extensions;
using Darkraise.Text.Structured.Models;
using Darkraise.Text.Utils;

namespace Darkraise.Text.Structured;

internal class StructuredTextReader : IStructuredTextReader
{
    long deep = 0;
    protected StructuredTextOptions Configuration { get; }
    protected StructuredTextOptions.RegexPattern RegexPattern { get; }

    internal StructuredTextReader(StructuredTextOptions config)
    {
        Configuration = config;
        RegexPattern = new StructuredTextOptions.RegexPattern(config);
    }

    public IEnumerable<ParseData> ReadFromText(string content)
    {
        var matches = Regex.Matches(content, RegexPattern.GetBlock, RegexOptions.Compiled).OfType<Match>();
        var opens = matches.Where(m => m.Value.ContainsAny(Configuration.StartBrackets)).ToList();
        var closes = matches.Where(m => m.Value.In(Configuration.EndBrackets)).ToList();

        //var workerThread = new Thread(new ThreadStart(() =>
        //{
        //    var allBlocks = PopulateParseData(null, null, content, opens, closes, 0).ToList();
        //    var rootBlocks = allBlocks.Where(p => p.Level == 0);
        //    foreach (var root in rootBlocks)
        //    {
        //        PopulateRelationship(root, allBlocks);
        //    }
        //    var xxx = 1;
        //}), int.MaxValue);
        //workerThread.Start();
        //workerThread.Join();

        var allBlocks = PopulateParseData(null, null, content, opens, closes, 0).ToList();
        var rootBlocks = allBlocks.Where(p => p.Level == 0);
        foreach (var root in rootBlocks)
        {
            PopulateRelationship(root, allBlocks);
        }

        return allBlocks;

        //var allBlocks = PopData(opens, closes).ToList();
        //var rootBlocks = allBlocks.Where(p => p.Level == 0);
        //foreach (var root in rootBlocks)
        //{
        //    PopulateRelationship(root, allBlocks);
        //}

        //return rootBlocks.Select(pd => Block.CreateFrom(pd));
        //throw new NotImplementedException();
    }

    public IEnumerable<ParseData> ReadFromFile(string filePath)
    {
        return ReadFromText(File.ReadAllText(filePath, Encoding.UTF8));
    }

    public IEnumerable<ParseData> ReadFromStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new StreamReader(
            stream,
            Configuration.Encoding,
            detectEncodingFromByteOrderMarks: true,
            leaveOpen: true
        );
        return ReadFromText(reader.ReadToEnd());
    }

    public string GetBlockName(string blockContent)
    {
        var match = Regex.Match(blockContent, RegexPattern.GetBlockName);
        return match.Success ? match.Value : Constants.DEFAULT_BLOCK_NAME;
    }

    public IEnumerable<string> SplitContentToLines(string blockContent)
    {
        var content = Regex.Match(blockContent, RegexPattern.GetBlockContent, RegexOptions.Singleline);
        return Regex
            .Split(content.Value, Environment.NewLine)
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrEmpty(line));
    }

    private IEnumerable<ParseData> PopulateParseData(
        Match open,
        Match close,
        string content,
        List<Match> opens,
        List<Match> closes,
        int currentLevel
    )
    {
        if (open == null && opens.Count > 0)
        {
            open = opens[0];
            close ??= closes.FirstOrDefault(m => m.Index > open.Index);
        }
        if (open != null && close != null)
        {
            var nextOpen = opens.FirstOrDefault(m => m.Index > open.Index);
            var nextClose = closes.FirstOrDefault(m => m.Index > close.Index);
            var prevOpen = opens.LastOrDefault(m => m.Index < open.Index);
            var prevClose = closes.LastOrDefault(m => m.Index < close.Index);

            if (nextOpen == null)
            {
                var result = new ParseData
                {
                    Level = currentLevel,
                    StartIndex = open.Index,
                    Length = close.Index - open.Index + 1,
                    Content = content.Substring(open.Index, close.Index - open.Index + 1),
                };
                //result.ContentBuilder.Append(content.Substring(result.StartIndex, result.Length));
                opens.Remove(open);
                closes.Remove(close);
                yield return result;

                foreach (var pd in PopulateParseData(prevOpen, nextClose, content, opens, closes, currentLevel - 1))
                {
                    yield return pd;
                }
            }
            else
            {
                if (nextOpen.Index < close.Index) // Next child
                {
                    foreach (var pd in PopulateParseData(nextOpen, close, content, opens, closes, currentLevel + 1))
                    {
                        yield return pd;
                    }
                }
                else
                {
                    var result = new ParseData
                    {
                        Level = currentLevel,
                        StartIndex = open.Index,
                        Length = close.Index - open.Index + 1,
                        Content = content.Substring(open.Index, close.Index - open.Index + 1),
                    };
                    //var l = content.Length;
                    //var meow = content.Substring(result.StartIndex, result.Length);
                    //result.ContentBuilder = new StringBuilder(meow);
                    opens.Remove(open);
                    closes.Remove(close);
                    yield return result;

                    if (nextOpen.Index > nextClose.Index)
                    {
                        foreach (var pd in PopulateParseData(prevOpen, nextClose, content, opens, closes, currentLevel - 1))
                        {
                            yield return pd;
                        }
                    }
                    else
                    {
                        foreach (var pd in PopulateParseData(nextOpen, nextClose, content, opens, closes, currentLevel))
                        {
                            yield return pd;
                        }
                    }
                }
            }
        }
    }

    private static IEnumerable<ParseData> PopData(List<Match> opens, List<Match> closes)
    {
        Match open = null,
            close = null;
        if (opens.Count > 0)
        {
            open = opens[0];
            close = closes.FirstOrDefault(m => m.Index > open.Index);
        }

        int level = 0;
        int count = 0;
        while (open != null && close != null)
        {
            var nextOpen = opens.FirstOrDefault(m => m.Index > open.Index);
            var nextClose = closes.FirstOrDefault(m => m.Index > close.Index);
            var prevOpen = opens.LastOrDefault(m => m.Index < open.Index);
            var prevClose = closes.LastOrDefault(m => m.Index < close.Index);

            if (nextOpen == null)
            {
                var result = new ParseData
                {
                    Level = level,
                    StartIndex = open.Index,
                    Length = close.Index - open.Index + 1,
                };
                //result.ContentBuilder.Append(content.Substring(result.StartIndex, result.Length));
                opens.Remove(open);
                closes.Remove(close);
                yield return result;

                open = nextOpen;
                close = nextClose;
                level--;
            }
            else
            {
                if (nextOpen.Index < close.Index) // Next child
                {
                    open = nextOpen;
                    level++;
                }
                else
                {
                    var result = new ParseData
                    {
                        Level = level,
                        StartIndex = open.Index,
                        Length = close.Index - open.Index + 1,
                    };
                    //var l = content.Length;
                    //var meow = content.Substring(result.StartIndex, result.Length);
                    //result.ContentBuilder = new StringBuilder(meow);
                    opens.Remove(open);
                    closes.Remove(close);
                    yield return result;

                    if (nextOpen.Index > nextClose.Index)
                    {
                        open = prevOpen;
                        close = nextClose;
                        level--;
                    }
                    else
                    {
                        open = nextOpen;
                        close = nextClose;
                    }
                }
            }

            if (open == null && opens.Count > 0)
            {
                open = opens[0];
                close ??= closes.FirstOrDefault(m => m.Index > open.Index);
            }
        }
    }

    private static void PopulateRelationship(ParseData parent, IEnumerable<ParseData> allItems)
    {
        foreach (var child in allItems.Where(p => p.Level == parent.Level + 1))
        {
            if (child.IsChildOf(parent))
            {
                child.Parent = parent;
                parent.Children.Add(child);
                //parent.ContentBuilder.Replace(child.ContentBuilder.ToString(), "");
                PopulateRelationship(child, allItems);
            }
        }
    }
}
