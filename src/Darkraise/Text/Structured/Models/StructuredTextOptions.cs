using System.Collections.Generic;
using System.Linq;
using System.Text;
using Darkraise.Extensions;

namespace Darkraise.Text.Structured.Models;

internal class StructuredTextOptions
{
    public List<string> StartBrackets { get; set; }
    public List<string> EndBrackets { get; set; }
    public char Indentation { get; set; }
    public int IndentCount { get; set; }
    public Encoding Encoding { get; set; }

    internal class RegexPattern(StructuredTextOptions configuration)
    {
        public string GetBlock { get; } =
            $@"((\w+)(?:.*({string.Join("|", configuration.StartBrackets.Select(s => s.EscapeRegexString()))}))|({string.Join("|", configuration.EndBrackets.Select(s => s.EscapeRegexString()))}))";
        public string GetBlockName { get; } =
            $@"^(\w+)(?=.*({string.Join("|", configuration.StartBrackets.Select(s => s.EscapeRegexString()))}))";
        public string GetBlockContent { get; } =
            $@"(?<=({string.Join("|", configuration.StartBrackets.Select(s => s.EscapeRegexString()))})).*?(?=({string.Join("|", configuration.EndBrackets.Select(s => s.EscapeRegexString()))}))";
    }
}
