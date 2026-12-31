using System.Xml.XPath;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// XPath (DOM §8): document.evaluate, XPathEvaluator, XPathExpression and XPathResult over .NET's XPath 1.0. Each step of a
// navigator is one of the script's, so an expression that does not end is stopped as a loop is.
internal sealed partial class DomBindings
{
    // More than any page writes. .NET's parser has a limit of its own for how deep one is nested.
    private const int MaxXPathLength = 10_000;

    private JsObject _expressionPrototype = null!;
    private JsObject _resultPrototype = null!;

    private void AddXPath()
    {
        JsObject p = _expressionPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("XPathExpression", p, null, null);
        Method(
            p,
            "evaluate",
            1,
            static (realm, self, arguments) =>
            {
                DomXPath expression = self.ObjectOrNull as DomXPath ?? throw JsException.Type("Illegal invocation");
                HtmlNode node = NodeArgument(arguments, 0, "evaluate", "XPathExpression");
                return Of(realm).Evaluate(expression, node, Argument(arguments, 1), "XPathExpression");
            }
        );
        var evaluator = new JsObject(Realm.ObjectPrototype);
        Interface(
            "XPathEvaluator",
            evaluator,
            null,
            (realm, _, newTarget) => new JsObject(Realm.PrototypeFor(newTarget, evaluator)).AsValue()
        );
        foreach ((JsObject target, string type) in new[] { (DocumentPrototype, "Document"), (evaluator, "XPathEvaluator") })
        {
            Method(
                target,
                "createExpression",
                1,
                (realm, _, arguments) =>
                {
                    RequireArguments(arguments, 1, "createExpression", type);
                    return Of(realm)
                        .Compiled(Text(realm, arguments[0]), Argument(arguments, 1), "createExpression", type)
                        .AsValue();
                }
            );
            Method(
                target,
                "evaluate",
                2,
                (realm, _, arguments) =>
                {
                    RequireArguments(arguments, 2, "evaluate", type);
                    DomBindings dom = Of(realm);
                    string text = Text(realm, arguments[0]);
                    HtmlNode node = NodeArgument(arguments, 1, "evaluate", type);
                    return dom.Evaluate(
                        dom.Compiled(text, Argument(arguments, 2), "evaluate", type),
                        node,
                        Argument(arguments, 3),
                        type
                    );
                }
            );
            Method(target, "createNSResolver", 1, static (_, _, arguments) => Argument(arguments, 0));
        }
        AddXPathResult();
    }

    private void AddXPathResult()
    {
        JsObject p = _resultPrototype = new JsObject(Realm.ObjectPrototype);
        NativeFunction constructor = Interface("XPathResult", p, null, null);
        foreach (JsObject target in new[] { constructor, p })
            AddConstants(
                target,
                ("ANY_TYPE", 0),
                ("NUMBER_TYPE", 1),
                ("STRING_TYPE", 2),
                ("BOOLEAN_TYPE", 3),
                ("UNORDERED_NODE_ITERATOR_TYPE", 4),
                ("ORDERED_NODE_ITERATOR_TYPE", 5),
                ("UNORDERED_NODE_SNAPSHOT_TYPE", 6),
                ("ORDERED_NODE_SNAPSHOT_TYPE", 7),
                ("ANY_UNORDERED_NODE_TYPE", 8),
                ("FIRST_ORDERED_NODE_TYPE", 9)
            );
        Getter(p, "resultType", static (_, self, _) => ResultThis(self).Type);
        Getter(p, "numberValue", static (_, self, _) => ResultThis(self).Of(1, "a number").Value);
        Getter(p, "stringValue", static (_, self, _) => ResultThis(self).Of(2, "a string").Value);
        Getter(p, "booleanValue", static (_, self, _) => ResultThis(self).Of(3, "a boolean").Value);
        Getter(p, "singleNodeValue", static (_, self, _) => ResultThis(self).Single());
        Getter(p, "snapshotLength", static (_, self, _) => ResultThis(self).Snapshot().Length);
        Getter(p, "invalidIteratorState", static (realm, self, _) => ResultThis(self).IsPast(Of(realm)));
        Method(p, "iterateNext", 0, static (realm, self, _) => ResultThis(self).Next(Of(realm)));
        Method(
            p,
            "snapshotItem",
            1,
            static (realm, self, arguments) =>
            {
                JsValue[] nodes = ResultThis(self).Snapshot();
                double index = Operations.ToNumber(realm, Argument(arguments, 0));
                return index >= 0 && index < nodes.Length ? nodes[(int)index] : JsValue.Null;
            }
        );
    }

    private static DomXPathResult ResultThis(JsValue self) =>
        self.ObjectOrNull as DomXPathResult ?? throw JsException.Type("Illegal invocation");

    private DomXPath Compiled(string text, JsValue resolver, string method, string type)
    {
        Interpreter.EnsureStack();
        XPathExpression? expression = null;
        if (text.Length <= MaxXPathLength)
        {
            // The tree .NET makes of it has an object for each name and each operator.
            Heap.Step(1 + text.Length / 4);
            // Of the same length one can take a hundred times what another does, so what it took is measured.
            long before = GC.GetAllocatedBytesForCurrentThread();
            try
            {
                expression = XPathExpression.Compile(XPathTexts.Rewritten(text));
            }
            catch (Exception e) when (IsWrongExpression(e)) { }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Heap.Allocate(bytes);
            try
            {
                if (expression is not null)
                {
                    expression.SetContext(new XPathNames(Realm, resolver.ObjectOrNull));
                    return new DomXPath(_expressionPrototype, expression, bytes, resolver.ObjectOrNull);
                }
            }
            catch (Exception e) when (IsWrongExpression(e)) { }
        }
        throw Error("SyntaxError", method, type, $"The string '{Operations.Shortened(text)}' is not a valid XPath expression.");
    }

    // .NET tells of a wrong expression by several exceptions.
    private static bool IsWrongExpression(Exception e) =>
        e is XPathException or ArgumentException or FormatException or OverflowException;

    private JsValue Evaluate(DomXPath expression, HtmlNode node, JsValue wanted, string type)
    {
        double asked = wanted.IsUndefined ? 0 : Operations.ToNumber(Realm, wanted);
        int kind = asked is >= 0 and <= 9 ? (int)asked : 0;
        try
        {
            Interpreter.EnsureStack();
            Heap.Step(1 + (int)(expression.Bytes / 1024));
            // The value of an expression is found with its state, so each evaluation has its own.
            long before = GC.GetAllocatedBytesForCurrentThread();
            XPathExpression own = expression.Expression.Clone();
            Heap.Allocate(GC.GetAllocatedBytesForCurrentThread() - before);
            object found = new DomNavigator(node).Evaluate(own);
            return Result(found, kind, type);
        }
        catch (Exception e) when (e is XPathException or ArgumentException or InvalidOperationException or FormatException)
        {
            if (e is XPathException ended)
                XPathTexts.ThrowCause(ended);
            throw Error("SyntaxError", "evaluate", type, "The expression cannot be evaluated.");
        }
    }

    private JsValue Result(object found, int kind, string type)
    {
        if (found is XPathNodeIterator set)
        {
            if (kind is 0 or > 3)
            {
                var nodes = new List<JsValue>();
                bool isOne = kind is 8 or 9;
                while (!(isOne && nodes.Count == 1) && set.MoveNext())
                {
                    Heap.Step();
                    Heap.Allocate(Heap.ValueBytes);
                    if (set.Current is DomNavigator at)
                        nodes.Add(at.NodeOf(this));
                }
                return new DomXPathResult(
                    _resultPrototype,
                    kind == 0 ? 4 : kind,
                    JsValue.Undefined,
                    [.. nodes],
                    _changes
                ).AsValue();
            }
            bool isAny = set.MoveNext();
            if (kind == 3)
                return Plain(3, isAny);
            string text = isAny ? set.Current!.Value : "";
            return kind == 2 ? Plain(2, text) : Plain(1, XPathTexts.Number(text));
        }
        if (kind > 3)
            throw Realm.DomException(
                "TypeError",
                $"Failed to execute 'evaluate' on '{type}': The result is not a node set, and therefore cannot be converted to the desired type."
            );
        int own =
            found is double ? 1
            : found is string ? 2
            : 3;
        return (kind == 0 ? own : kind, found) switch
        {
            (1, double number) => Plain(1, number),
            (1, bool truth) => Plain(1, truth ? 1 : 0),
            (1, _) => Plain(1, XPathTexts.Number((string)found)),
            (2, double number) => Plain(2, NumberFormatter.ToString(number)),
            (2, bool truth) => Plain(2, truth ? "true" : "false"),
            (2, _) => Plain(2, (string)found),
            (_, double number) => Plain(3, number != 0 && !double.IsNaN(number)),
            (_, string text) => Plain(3, text.Length > 0),
            _ => Plain(3, (bool)found),
        };

        JsValue Plain(int of, JsValue value) => new DomXPathResult(_resultPrototype, of, value, [], 0).AsValue();
    }

    /// <summary>The number that every change of the document's tree and attributes raises.</summary>
    internal long Changes => _changes;
}
