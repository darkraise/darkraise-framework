using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Web;

/// <summary>
/// What the documents of all frames of a window hold together: as many nodes and as much markup as one page may. Each parser
/// gets what is left. Used on the owner thread.
/// </summary>
internal sealed class FrameDocuments
{
    // Below this a page would be a few words of itself.
    private const int LeastNodes = 100;

    private long _nodes;
    private long _characters;

    /// <summary>What one document took of it.</summary>
    internal readonly record struct Part(long Nodes, long Characters);

    /// <summary>The options for the next document, or null when nothing is left.</summary>
    public HtmlParserOptions? OptionsFor(HtmlParserOptions options)
    {
        long nodes = options.MaxNodes - _nodes;
        long characters = options.MaxInputLength - _characters;
        return nodes < LeastNodes || characters < LeastNodes
            ? null
            : new HtmlParserOptions
            {
                BrowserLineBreaks = options.BrowserLineBreaks,
                RunsScripts = options.RunsScripts,
                AllowsShadowTrees = options.AllowsShadowTrees,
                MaxNodes = (int)nodes,
                MaxInputLength = (int)characters,
            };
    }

    public Part Take(HtmlDocument document)
    {
        var part = new Part(document.ParsedNodes, document.ParsedLength);
        _nodes += part.Nodes;
        _characters += part.Characters;
        return part;
    }

    public void Give(Part part)
    {
        _nodes -= part.Nodes;
        _characters -= part.Characters;
    }
}
