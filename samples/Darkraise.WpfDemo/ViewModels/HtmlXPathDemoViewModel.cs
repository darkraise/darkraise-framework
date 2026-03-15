using System.Windows.Input;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Serialization;
using Darkraise.Text.Html.XPath;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class HtmlXPathDemoViewModel : DarkraiseScreen
{
    private string _htmlInput = """
        <html>
        <head><title>Demo Page</title></head>
        <body>
            <div id="main" class="container">
                <h1>Hello World</h1>
                <p class="intro">Welcome to <strong>Darkraise</strong> HTML parser.</p>
                <ul>
                    <li>Item 1</li>
                    <li>Item 2</li>
                    <li class="active">Item 3</li>
                </ul>
                <a href="https://example.com">Link 1</a>
                <a href="https://test.com">Link 2</a>
            </div>
            <footer><p>Footer text</p></footer>
        </body>
        </html>
        """;

    private string _xpathQuery = "//li";
    private string _queryResult = "";
    private string _serializedOutput = "";
    private string _domTree = "";

    public HtmlXPathDemoViewModel()
    {
        DisplayName = "HTML & XPath";
    }

    public string HtmlInput
    {
        get => _htmlInput;
        set => Set(ref _htmlInput, value);
    }

    public string XPathQuery
    {
        get => _xpathQuery;
        set => Set(ref _xpathQuery, value);
    }

    public string QueryResult
    {
        get => _queryResult;
        set => Set(ref _queryResult, value);
    }

    public string SerializedOutput
    {
        get => _serializedOutput;
        set => Set(ref _serializedOutput, value);
    }

    public string DomTree
    {
        get => _domTree;
        set => Set(ref _domTree, value);
    }

    public ICommand ParseHtmlCommand => new RelayCommand(ParseHtml);
    public ICommand RunXPathCommand => new RelayCommand(RunXPath);
    public ICommand SerializeIndentedCommand => new RelayCommand(SerializeIndented);
    public ICommand SerializeMinifiedCommand => new RelayCommand(SerializeMinified);
    public ICommand ManipulateDomCommand => new RelayCommand(ManipulateDom);
    public ICommand EvaluateStringCommand => new RelayCommand(EvaluateString);
    public ICommand EvaluateNumberCommand => new RelayCommand(EvaluateNumber);
    public ICommand EvaluateBooleanCommand => new RelayCommand(EvaluateBoolean);

    private void ParseHtml()
    {
        try
        {
            var doc = HtmlParser.Parse(HtmlInput);
            DomTree = BuildDomTree(doc, 0);
            QueryResult = $"Parsed successfully. Document has {CountNodes(doc)} nodes.";
        }
        catch (Exception ex)
        {
            QueryResult = $"Parse error: {ex.Message}";
        }
    }

    private void RunXPath()
    {
        try
        {
            var doc = HtmlParser.Parse(HtmlInput);
            var nodes = doc.SelectNodes(XPathQuery);
            var lines = new List<string> { $"XPath: {XPathQuery}", $"Found {nodes.Count} node(s):", "" };
            foreach (var node in nodes)
            {
                if (node is HtmlElement el)
                    lines.Add($"  <{el.TagName}> — {el.InnerText.Trim()}");
                else if (node is HtmlTextNode txt)
                    lines.Add($"  Text: {txt.Text.Trim()}");
                else
                    lines.Add($"  {node.GetType().Name}");
            }

            QueryResult = string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            QueryResult = $"XPath error: {ex.Message}";
        }
    }

    private void EvaluateString()
    {
        try
        {
            var doc = HtmlParser.Parse(HtmlInput);
            var result = XPathEvaluator.Default.EvaluateString(XPathQuery, doc);
            QueryResult = $"XPath: {XPathQuery}\nString result: \"{result}\"";
        }
        catch (Exception ex)
        {
            QueryResult = $"Evaluate error: {ex.Message}";
        }
    }

    private void EvaluateNumber()
    {
        try
        {
            var doc = HtmlParser.Parse(HtmlInput);
            var result = XPathEvaluator.Default.EvaluateNumber(XPathQuery, doc);
            QueryResult = $"XPath: {XPathQuery}\nNumber result: {result}";
        }
        catch (Exception ex)
        {
            QueryResult = $"Evaluate error: {ex.Message}";
        }
    }

    private void EvaluateBoolean()
    {
        try
        {
            var doc = HtmlParser.Parse(HtmlInput);
            var result = XPathEvaluator.Default.EvaluateBoolean(XPathQuery, doc);
            QueryResult = $"XPath: {XPathQuery}\nBoolean result: {result}";
        }
        catch (Exception ex)
        {
            QueryResult = $"Evaluate error: {ex.Message}";
        }
    }

    private void SerializeIndented()
    {
        try
        {
            var doc = HtmlParser.Parse(HtmlInput);
            SerializedOutput = HtmlWriter.Write(doc, HtmlWriterOptions.Indented);
        }
        catch (Exception ex)
        {
            SerializedOutput = $"Error: {ex.Message}";
        }
    }

    private void SerializeMinified()
    {
        try
        {
            var doc = HtmlParser.Parse(HtmlInput);
            SerializedOutput = HtmlWriter.Write(doc, HtmlWriterOptions.Default);
        }
        catch (Exception ex)
        {
            SerializedOutput = $"Error: {ex.Message}";
        }
    }

    private void ManipulateDom()
    {
        try
        {
            var doc = HtmlParser.Parse(HtmlInput);

            var newDiv = doc.CreateElement("div");
            newDiv.SetAttribute("id", "injected");
            newDiv.SetAttribute("class", "highlight");
            newDiv.AppendChild(doc.CreateTextNode("This element was added via DOM manipulation!"));

            doc.Body?.AppendChild(newDiv);

            var newLi = doc.CreateElement("li");
            newLi.SetAttribute("class", "new");
            newLi.AppendChild(doc.CreateTextNode("Item 4 (added)"));
            var ul = doc.SelectSingleNode("//ul") as HtmlElement;
            ul?.AppendChild(newLi);

            SerializedOutput = HtmlWriter.Write(doc, HtmlWriterOptions.Indented);
            QueryResult = "DOM manipulation complete. Added <div id='injected'> to body and <li> to <ul>.";
        }
        catch (Exception ex)
        {
            QueryResult = $"DOM manipulation error: {ex.Message}";
        }
    }

    private static string BuildDomTree(HtmlNode node, int depth)
    {
        var indent = new string(' ', depth * 2);
        var lines = new List<string>();

        switch (node)
        {
            case HtmlDocument doc:
                lines.Add($"{indent}#document");
                foreach (var child in doc.ChildNodes)
                    lines.Add(BuildDomTree(child, depth + 1));
                break;
            case HtmlElement el:
                var attrs = el.Attributes.Any()
                    ? " " + string.Join(" ", el.Attributes.Select(a => $"{a.Name}=\"{a.Value}\""))
                    : "";
                lines.Add($"{indent}<{el.TagName}{attrs}>");
                foreach (var child in el.ChildNodes)
                    lines.Add(BuildDomTree(child, depth + 1));
                break;
            case HtmlTextNode txt when !string.IsNullOrWhiteSpace(txt.Text):
                lines.Add($"{indent}\"{txt.Text.Trim()}\"");
                break;
            case HtmlComment comment:
                lines.Add($"{indent}<!-- {comment.Data} -->");
                break;
        }

        return string.Join("\n", lines);
    }

    private static int CountNodes(HtmlNode node)
    {
        var count = 1;
        if (node is HtmlDocument doc)
        {
            foreach (var child in doc.ChildNodes)
                count += CountNodes(child);
        }
        else if (node is HtmlElement el)
        {
            foreach (var child in el.ChildNodes)
                count += CountNodes(child);
        }
        return count;
    }
}
