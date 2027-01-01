using System.Globalization;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Inference.Templates;

/// <param name="Body">The whole template.</param>
/// <param name="Names">Every variable that it reads.</param>
internal sealed record ParsedTemplate(IReadOnlyList<TemplateStatement> Body, IReadOnlySet<string> Names);

/// <summary>
/// Makes statements of the tokens of a template. Whatever it does not know is refused here and by its name, so a template that
/// was read uses nothing that the rendering lacks.
/// </summary>
internal sealed class TemplateParser
{
    internal const int MaxNesting = 64;

    // Words that end or join expressions and so are no names of variables.
    private static readonly HashSet<string> Reserved = ["and", "else", "if", "in", "is", "not", "or"];

    // Variables that Jinja itself gives to macros and to templates that extend others.
    private static readonly HashSet<string> Hidden = ["caller", "kwargs", "self", "super", "varargs"];

    private static readonly HashSet<string> MapMakers = ["dict", "namespace"];

    private static readonly HashSet<string> Continuations =
    [
        "elif",
        "else",
        "endfor",
        "endgeneration",
        "endif",
        "endmacro",
        "endset",
    ];

    private readonly List<TemplateToken> _tokens;
    private readonly CancellationToken _cancellationToken;
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private readonly HashSet<string> _macros = new(StringComparer.Ordinal);
    private readonly List<(string Name, int Line)> _macroCalls = [];
    private int _next;
    private int _nesting;
    private int _loops;

    private TemplateParser(List<TemplateToken> tokens, CancellationToken cancellationToken)
    {
        _tokens = tokens;
        _cancellationToken = cancellationToken;
    }

    private TemplateToken Current => _tokens[_next];

    /// <exception cref="FileFormatException">The template is broken, or uses something that is not supported.</exception>
    internal static ParsedTemplate Parse(string template, CancellationToken cancellationToken)
    {
        TemplateParser parser = new(TemplateLexer.Read(template, cancellationToken), cancellationToken);
        IReadOnlyList<TemplateStatement> body = parser.ReadBody(out string? end);
        if (end is not null)
            throw TemplateLexer.Broken(parser.Current.Line, $"'{end}' ends nothing");
        // A macro can be called above the place where it stands.
        foreach ((string name, int line) in parser._macroCalls)
        {
            if (!parser._macros.Contains(name))
                throw TemplateLexer.Unsupported(line, $"the function {TemplateLexer.Quote(name)}");
        }

        return new ParsedTemplate(body, parser._names);
    }

    internal static bool IsGlobal(string name) => TemplateFunctions.Globals.ContainsKey(name) || MapMakers.Contains(name);

    // Ends at the end of the template or behind the name of a tag that continues or ends the statement around it.
    private List<TemplateStatement> ReadBody(out string? end)
    {
        Enter();
        List<TemplateStatement> body = [];
        end = null;
        while (Current.Kind != TemplateTokenKind.End && end is null)
        {
            TemplateToken token = Take();
            switch (token.Kind)
            {
                case TemplateTokenKind.Data:
                    body.Add(new DataStatement(MarkedText.FromTemplate(token.Text), token.Line));
                    break;
                case TemplateTokenKind.VariableStart:
                    body.Add(new OutputStatement(ReadExpression(), token.Line));
                    Expect(TemplateTokenKind.VariableEnd);
                    break;
                default:
                    string name = TakeName();
                    if (Continuations.Contains(name))
                        end = name;
                    else
                        body.Add(ReadStatement(name, token.Line));
                    break;
            }
        }

        _nesting--;
        return body;
    }

    private List<TemplateStatement> ReadBodyUntil(string wanted, string statement, int line)
    {
        List<TemplateStatement> body = ReadBody(out string? end);
        ExpectEnd(end, wanted, statement, line);
        return body;
    }

    private void ExpectEnd(string? end, string wanted, string statement, int line)
    {
        if (statement == "for" && end == "else")
            throw TemplateLexer.Unsupported(Current.Line, "the 'else' of a 'for'");
        if (end != wanted)
            throw TemplateLexer.Broken(line, $"the '{statement}' has no '{wanted}'");
        ExpectBlockEnd();
    }

    private TemplateStatement ReadStatement(string name, int line)
    {
        switch (name)
        {
            case "if":
                return ReadIf(line);
            case "for":
                return ReadFor(line);
            case "set":
                return ReadSet(line);
            case "macro":
                return ReadMacro(line);
            case "generation":
                ExpectBlockEnd();
                return new GenerationStatement(ReadBodyUntil("endgeneration", name, line), line);
            case "break" or "continue":
                if (_loops == 0)
                    throw TemplateLexer.Broken(line, $"the '{name}' is in no loop");
                ExpectBlockEnd();
                return name == "break" ? new BreakStatement(line) : new ContinueStatement(line);
            default:
                throw TemplateLexer.Unsupported(line, $"the statement {TemplateLexer.Quote(name)}");
        }
    }

    private IfStatement ReadIf(int line)
    {
        List<IfBranch> branches = [];
        List<TemplateStatement> other = [];
        string? end;
        do
        {
            TemplateExpression condition = ReadExpression();
            ExpectBlockEnd();
            branches.Add(new IfBranch(condition, ReadBody(out end)));
        } while (end == "elif");

        if (end == "else")
        {
            ExpectBlockEnd();
            other = ReadBody(out end);
        }

        ExpectEnd(end, "endif", "if", line);
        return new IfStatement(branches, other, line);
    }

    private ForStatement ReadFor(int line)
    {
        List<string> targets = [];
        do targets.Add(TakeTarget());
        while (Skip(","));
        if (TakeName() != "in")
            throw TemplateLexer.Broken(line, "the 'for' has no 'in'");
        TemplateExpression elements = ReadOr();
        if (IsName("if"))
            throw TemplateLexer.Unsupported(line, "the condition of a 'for'");
        if (IsName("recursive"))
            throw TemplateLexer.Unsupported(line, "a recursive 'for'");
        ExpectBlockEnd();
        _loops++;
        List<TemplateStatement> body = ReadBodyUntil("endfor", "for", line);
        _loops--;
        return new ForStatement(targets, elements, body, line);
    }

    private TemplateStatement ReadSet(int line)
    {
        string name = TakeTarget();
        string? attribute = Skip(".") ? TakeName() : null;
        if (Skip("="))
        {
            TemplateExpression value = ReadExpression();
            ExpectBlockEnd();
            return new SetStatement(name, attribute, value, line);
        }

        if (attribute is not null || IsOperator(",") || IsOperator("|"))
            throw TemplateLexer.Unsupported(line, "this form of 'set'");
        ExpectBlockEnd();
        return new SetBlockStatement(name, ReadBodyUntil("endset", "set", line), line);
    }

    private MacroStatement ReadMacro(int line)
    {
        string name = TakeTarget();
        // Its calls would reach the function.
        if (IsGlobal(name))
            throw TemplateLexer.Unsupported(line, $"a macro with the name of the function '{name}'");
        _macros.Add(name);
        ExpectOperator("(");
        List<MacroParameter> parameters = [];
        while (!Skip(")"))
        {
            if (parameters.Count > 0)
                ExpectOperator(",");
            string parameter = TakeTarget();
            parameters.Add(new MacroParameter(parameter, Skip("=") ? ReadExpression() : null));
        }

        ExpectBlockEnd();
        int loops = _loops;
        _loops = 0;
        List<TemplateStatement> body = ReadBodyUntil("endmacro", "macro", line);
        _loops = loops;
        return new MacroStatement(name, parameters, body, line);
    }

    private TemplateExpression ReadExpression()
    {
        Enter();
        TemplateExpression value = ReadOr();
        while (SkipName("if"))
        {
            TemplateExpression condition = ReadOr();
            value = new ConditionalExpression(condition, value, SkipName("else") ? ReadExpression() : null);
        }

        _nesting--;
        return value;
    }

    private TemplateExpression ReadOr()
    {
        TemplateExpression left = ReadAnd();
        while (SkipName("or"))
            left = new BinaryExpression(BinaryOperator.Or, left, ReadAnd());
        return left;
    }

    private TemplateExpression ReadAnd()
    {
        TemplateExpression left = ReadNot();
        while (SkipName("and"))
            left = new BinaryExpression(BinaryOperator.And, left, ReadNot());
        return left;
    }

    private TemplateExpression ReadNot()
    {
        if (!SkipName("not"))
            return ReadComparison();
        Enter();
        TemplateExpression operand = ReadNot();
        _nesting--;
        return new NotExpression(operand);
    }

    private TemplateExpression ReadComparison()
    {
        TemplateExpression first = ReadSum();
        List<(ComparisonOperator, TemplateExpression)> others = [];
        while (TakeComparison() is { } comparison)
            others.Add((comparison, ReadSum()));
        return others.Count == 0 ? first : new ComparisonExpression(first, others);
    }

    private ComparisonOperator? TakeComparison()
    {
        if (SkipName("in"))
            return ComparisonOperator.In;
        if (IsName("not") && _tokens[_next + 1] is { Kind: TemplateTokenKind.Name, Text: "in" })
        {
            _next += 2;
            return ComparisonOperator.NotIn;
        }

        ComparisonOperator? found = Current switch
        {
            { Kind: TemplateTokenKind.Operator, Text: "==" } => ComparisonOperator.Equal,
            { Kind: TemplateTokenKind.Operator, Text: "!=" } => ComparisonOperator.NotEqual,
            { Kind: TemplateTokenKind.Operator, Text: "<" } => ComparisonOperator.Less,
            { Kind: TemplateTokenKind.Operator, Text: "<=" } => ComparisonOperator.LessOrEqual,
            { Kind: TemplateTokenKind.Operator, Text: ">" } => ComparisonOperator.Greater,
            { Kind: TemplateTokenKind.Operator, Text: ">=" } => ComparisonOperator.GreaterOrEqual,
            _ => null,
        };
        if (found is not null)
            _next++;
        return found;
    }

    private TemplateExpression ReadSum()
    {
        TemplateExpression left = ReadJoined();
        while (true)
        {
            if (Skip("+"))
                left = new BinaryExpression(BinaryOperator.Add, left, ReadJoined());
            else if (Skip("-"))
                left = new BinaryExpression(BinaryOperator.Subtract, left, ReadJoined());
            else
                return left;
        }
    }

    // In Jinja "~" binds closer than "+".
    private TemplateExpression ReadJoined()
    {
        TemplateExpression left = ReadModulo();
        while (Skip("~"))
            left = new BinaryExpression(BinaryOperator.Join, left, ReadModulo());
        return left;
    }

    private TemplateExpression ReadModulo()
    {
        TemplateExpression left = ReadFiltered();
        while (Skip("%"))
            left = new BinaryExpression(BinaryOperator.Modulo, left, ReadFiltered());
        return left;
    }

    private TemplateExpression ReadFiltered()
    {
        TemplateExpression value = ReadNegated();
        while (true)
        {
            if (Skip("|"))
                value = ReadFilter(value);
            else if (SkipName("is"))
                value = ReadTest(value);
            else
                return value;
        }
    }

    private TemplateExpression ReadNegated()
    {
        if (!Skip("-"))
            return ReadMembers(ReadPrimary());
        Enter();
        TemplateExpression operand = ReadNegated();
        _nesting--;
        return new NegateExpression(operand);
    }

    private FunctionExpression ReadFilter(TemplateExpression target)
    {
        int line = Current.Line;
        string name = TakeName();
        if (name != "map")
            return BindCall(FindFilter(name, line), target, line);
        ExpectOperator("(");
        if (Current.Kind != TemplateTokenKind.Text)
            throw TemplateLexer.Unsupported(line, "the filter 'map' without the name of a filter");
        TemplateFunction mapped = FindFilter(Take().Text, line);
        ExpectOperator(")");
        return new FunctionExpression(mapped, target, BindArguments(mapped, [], [], line), IsForEach: true);
    }

    private static TemplateFunction FindFilter(string name, int line) =>
        TemplateFunctions.Filters.GetValueOrDefault(name)
        ?? throw TemplateLexer.Unsupported(line, $"the filter {TemplateLexer.Quote(name)}");

    private TemplateExpression ReadTest(TemplateExpression operand)
    {
        bool isNegated = SkipName("not");
        int line = Current.Line;
        string name = TakeName();
        if (!TemplateFunctions.Tests.TryGetValue(name, out Func<object?, bool>? test))
            throw TemplateLexer.Unsupported(line, $"the test {TemplateLexer.Quote(name)}");
        TestExpression expression = new(operand, test);
        return isNegated ? new NotExpression(expression) : expression;
    }

    private TemplateExpression ReadMembers(TemplateExpression target)
    {
        while (true)
        {
            int line = Current.Line;
            if (Skip("."))
            {
                string name = TakeName();
                if (IsOperator("("))
                    target = TemplateFunctions.Methods.TryGetValue(name, out TemplateFunction? method)
                        ? BindCall(method, target, line)
                        : throw TemplateLexer.Unsupported(line, $"the method {TemplateLexer.Quote(name)}");
                else if (_loops > 0 && target is NameExpression { Name: "loop" } && !LoopValue.Attributes.Contains(name))
                    throw TemplateLexer.Unsupported(line, $"{TemplateLexer.Quote("loop." + name)}");
                else
                    target = new AttributeExpression(target, name);
            }
            else if (Skip("["))
                target = ReadItem(target);
            else if (IsOperator("("))
                throw TemplateLexer.Unsupported(line, "the call of something that is no function by its name");
            else
                return target;
        }
    }

    private TemplateExpression ReadItem(TemplateExpression target)
    {
        TemplateExpression? start = IsOperator(":") ? null : ReadExpression();
        if (!IsOperator(":"))
        {
            ExpectOperator("]");
            return new ItemExpression(target, start!);
        }

        TemplateExpression? stop = ReadBound();
        TemplateExpression? step = ReadBound();
        ExpectOperator("]");
        return new SliceExpression(target, start, stop, step);

        TemplateExpression? ReadBound() => Skip(":") && !IsOperator(":") && !IsOperator("]") ? ReadExpression() : null;
    }

    private TemplateExpression ReadPrimary()
    {
        TemplateToken token = Take();
        switch (token.Kind)
        {
            case TemplateTokenKind.Text:
                StringBuilder text = new(token.Text);
                while (Current.Kind == TemplateTokenKind.Text)
                    text.Append(Take().Text);
                return new LiteralExpression(MarkedText.FromTemplate(text.ToString()));
            case TemplateTokenKind.Number:
                return long.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture, out long number)
                    ? new LiteralExpression(number)
                    : throw TemplateLexer.Unsupported(token.Line, "a number of more than 63 bits");
            case TemplateTokenKind.Name:
                return ReadNamed(token);
            case TemplateTokenKind.Operator when token.Text == "(":
                return ReadParentheses();
            case TemplateTokenKind.Operator when token.Text == "[":
                return new ListExpression(ReadList("]", []));
            case TemplateTokenKind.Operator when token.Text == "{":
                return ReadMap();
            default:
                throw Unexpected(token, "a value");
        }
    }

    private TemplateExpression ReadNamed(TemplateToken token)
    {
        string name = token.Text;
        switch (name)
        {
            case "true" or "True":
                return new LiteralExpression(true);
            case "false" or "False":
                return new LiteralExpression(false);
            case "none" or "None":
                return new LiteralExpression(null);
        }

        if (Reserved.Contains(name))
            throw Unexpected(token, "a value");
        if (Hidden.Contains(name))
            throw TemplateLexer.Unsupported(token.Line, $"the variable '{name}'");
        if (!IsOperator("("))
        {
            _names.Add(name);
            return new NameExpression(name);
        }

        if (TemplateFunctions.Globals.TryGetValue(name, out TemplateFunction? function))
            return BindCall(function, target: null, token.Line);
        (List<TemplateExpression> arguments, List<NamedArgument> named) = ReadArguments();
        if (!MapMakers.Contains(name))
        {
            _macroCalls.Add((name, token.Line));
            return new MacroCallExpression(name, arguments, named);
        }

        return arguments.Count == 0
            ? new NewMapExpression(named, IsNamespace: name == "namespace")
            : throw TemplateLexer.Unsupported(token.Line, $"'{name}' with a value that has no name");
    }

    private TemplateExpression ReadParentheses()
    {
        if (Skip(")"))
            return new ListExpression([]);
        TemplateExpression first = ReadExpression();
        if (Skip(")"))
            return first;
        ExpectOperator(",");
        return new ListExpression(ReadList(")", [first]));
    }

    private List<TemplateExpression> ReadList(string close, List<TemplateExpression> items)
    {
        while (!Skip(close))
        {
            items.Add(ReadExpression());
            if (!IsOperator(close))
                ExpectOperator(",");
        }

        return items;
    }

    private MapExpression ReadMap()
    {
        List<(TemplateExpression, TemplateExpression)> entries = [];
        while (!Skip("}"))
        {
            TemplateExpression key = ReadExpression();
            ExpectOperator(":");
            entries.Add((key, ReadExpression()));
            if (!IsOperator("}"))
                ExpectOperator(",");
        }

        return new MapExpression(entries);
    }

    private (List<TemplateExpression> Arguments, List<NamedArgument> Named) ReadArguments()
    {
        List<TemplateExpression> arguments = [];
        List<NamedArgument> named = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        ExpectOperator("(");
        while (!Skip(")"))
        {
            if (Current.Kind == TemplateTokenKind.Name && _tokens[_next + 1] is { Kind: TemplateTokenKind.Operator, Text: "=" })
            {
                TemplateToken name = Take();
                _next++;
                if (!names.Add(name.Text))
                    throw TemplateLexer.Broken(name.Line, $"the argument {TemplateLexer.Quote(name.Text)} is there twice");
                named.Add(new NamedArgument(name.Text, ReadExpression()));
            }
            else if (named.Count == 0)
                arguments.Add(ReadExpression());
            else
                throw Unexpected(Current, "an argument with a name");
            if (!IsOperator(")"))
                ExpectOperator(",");
        }

        return (arguments, named);
    }

    // The parentheses may be missing behind a filter.
    private FunctionExpression BindCall(TemplateFunction function, TemplateExpression? target, int line)
    {
        (List<TemplateExpression> arguments, List<NamedArgument> named) = IsOperator("(") ? ReadArguments() : ([], []);
        return new FunctionExpression(function, target, BindArguments(function, arguments, named, line), IsForEach: false);
    }

    private static TemplateExpression?[] BindArguments(
        TemplateFunction function,
        List<TemplateExpression> arguments,
        List<NamedArgument> named,
        int line
    )
    {
        if (arguments.Count > function.Parameters.Count)
            throw TemplateLexer.Unsupported(line, $"'{function.Name}' with {arguments.Count} arguments");
        TemplateExpression?[] bound = new TemplateExpression?[function.Parameters.Count];
        for (int i = 0; i < arguments.Count; i++)
            bound[i] = arguments[i];
        foreach (NamedArgument argument in named)
        {
            int place = Enumerable
                .Range(0, bound.Length)
                .FirstOrDefault(i => function.Parameters[i].Name == argument.Name && bound[i] is null, -1);
            if (place < 0)
                throw TemplateLexer.Unsupported(
                    line,
                    $"'{function.Name}' with the argument {TemplateLexer.Quote(argument.Name)}"
                );
            bound[place] = argument.Value;
        }

        for (int i = 0; i < bound.Length; i++)
        {
            if (bound[i] is null && function.Parameters[i].IsRequired)
                throw TemplateLexer.Broken(line, $"'{function.Name}' needs the argument '{function.Parameters[i].Name}'");
        }

        return bound;
    }

    private void Enter()
    {
        if (++_nesting > MaxNesting)
            throw TemplateLexer.Unsupported(Current.Line, $"a nesting of more than {MaxNesting}");
    }

    private TemplateToken Take()
    {
        _cancellationToken.ThrowIfCancellationRequested();
        TemplateToken token = Current;
        // The last token stays, so nothing reads past it.
        if (token.Kind != TemplateTokenKind.End)
            _next++;
        return token;
    }

    private string TakeName()
    {
        TemplateToken token = Take();
        return token.Kind == TemplateTokenKind.Name ? token.Text : throw Unexpected(token, "a name");
    }

    private string TakeTarget()
    {
        TemplateToken token = Current;
        string name = TakeName();
        return Reserved.Contains(name) ? throw Unexpected(token, "the name of a variable") : name;
    }

    private bool IsName(string name) => Current.Kind == TemplateTokenKind.Name && Current.Text == name;

    private bool IsOperator(string text) => Current.Kind == TemplateTokenKind.Operator && Current.Text == text;

    private bool SkipName(string name) => Skip(IsName(name));

    private bool Skip(string text) => Skip(IsOperator(text));

    private bool Skip(bool isThere)
    {
        if (isThere)
            _next++;
        return isThere;
    }

    private void ExpectOperator(string text)
    {
        if (!Skip(text))
            throw Unexpected(Current, $"'{text}'");
    }

    private void ExpectBlockEnd() => Expect(TemplateTokenKind.BlockEnd);

    private void Expect(TemplateTokenKind end)
    {
        if (IsOperator(","))
            throw TemplateLexer.Unsupported(Current.Line, "a tuple without parentheses");
        if (Current.Kind != end)
            throw Unexpected(Current, "the end of the tag");
        _next++;
    }

    private static MalformedFileException Unexpected(TemplateToken token, string wanted)
    {
        string found = token.Kind switch
        {
            TemplateTokenKind.Name or TemplateTokenKind.Number or TemplateTokenKind.Operator => TemplateLexer.Quote(token.Text),
            TemplateTokenKind.Text => "a text",
            TemplateTokenKind.VariableEnd or TemplateTokenKind.BlockEnd => "the end of the tag",
            _ => "the end of the template",
        };
        return TemplateLexer.Broken(token.Line, $"{found} stands where {wanted} has to be");
    }
}
