namespace Darkraise.Inference.Templates;

internal abstract record TemplateStatement(int Line);

internal sealed record DataStatement(MarkedText Text, int Line) : TemplateStatement(Line);

internal sealed record OutputStatement(TemplateExpression Value, int Line) : TemplateStatement(Line);

/// <param name="Branches">The first one whose condition holds is run.</param>
/// <param name="Else">Run when none of them holds.</param>
/// <param name="Line">Where it stands.</param>
internal sealed record IfStatement(IReadOnlyList<IfBranch> Branches, IReadOnlyList<TemplateStatement> Else, int Line)
    : TemplateStatement(Line);

internal sealed record IfBranch(TemplateExpression Condition, IReadOnlyList<TemplateStatement> Body);

/// <param name="Targets">The names for each element; several of them take it apart.</param>
/// <param name="Elements">What the loop goes through.</param>
/// <param name="Body">Run for each element.</param>
/// <param name="Line">Where it stands.</param>
internal sealed record ForStatement(
    IReadOnlyList<string> Targets,
    TemplateExpression Elements,
    IReadOnlyList<TemplateStatement> Body,
    int Line
) : TemplateStatement(Line);

/// <summary>Gives a variable, or an attribute of a namespace, a value.</summary>
internal sealed record SetStatement(string Name, string? Attribute, TemplateExpression Value, int Line) : TemplateStatement(Line);

/// <summary>Gives a variable the text that its body writes.</summary>
internal sealed record SetBlockStatement(string Name, IReadOnlyList<TemplateStatement> Body, int Line) : TemplateStatement(Line);

internal sealed record MacroStatement(
    string Name,
    IReadOnlyList<MacroParameter> Parameters,
    IReadOnlyList<TemplateStatement> Body,
    int Line
) : TemplateStatement(Line);

internal sealed record MacroParameter(string Name, TemplateExpression? Default);

/// <summary>What the model itself writes in a conversation; the mark is for training and changes nothing here.</summary>
internal sealed record GenerationStatement(IReadOnlyList<TemplateStatement> Body, int Line) : TemplateStatement(Line);

internal sealed record BreakStatement(int Line) : TemplateStatement(Line);

internal sealed record ContinueStatement(int Line) : TemplateStatement(Line);

internal abstract record TemplateExpression;

internal sealed record LiteralExpression(object? Value) : TemplateExpression;

internal sealed record NameExpression(string Name) : TemplateExpression;

internal sealed record ListExpression(IReadOnlyList<TemplateExpression> Items) : TemplateExpression;

internal sealed record MapExpression(IReadOnlyList<(TemplateExpression Key, TemplateExpression Value)> Entries)
    : TemplateExpression;

/// <summary>A call of <c>namespace</c> or <c>dict</c>.</summary>
internal sealed record NewMapExpression(IReadOnlyList<NamedArgument> Entries, bool IsNamespace) : TemplateExpression;

internal sealed record AttributeExpression(TemplateExpression Target, string Name) : TemplateExpression;

internal sealed record ItemExpression(TemplateExpression Target, TemplateExpression Key) : TemplateExpression;

internal sealed record SliceExpression(
    TemplateExpression Target,
    TemplateExpression? Start,
    TemplateExpression? Stop,
    TemplateExpression? Step
) : TemplateExpression;

internal sealed record NotExpression(TemplateExpression Operand) : TemplateExpression;

internal sealed record NegateExpression(TemplateExpression Operand) : TemplateExpression;

internal enum BinaryOperator
{
    And,
    Or,
    Add,
    Subtract,
    Modulo,

    /// <summary>Joins both sides as texts, whatever they are.</summary>
    Join,
}

internal sealed record BinaryExpression(BinaryOperator Operator, TemplateExpression Left, TemplateExpression Right)
    : TemplateExpression;

internal enum ComparisonOperator
{
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    In,
    NotIn,
}

/// <summary>As in Python, <c>a &lt; b &lt; c</c> holds when both comparisons do.</summary>
internal sealed record ComparisonExpression(
    TemplateExpression First,
    IReadOnlyList<(ComparisonOperator Operator, TemplateExpression Operand)> Others
) : TemplateExpression;

/// <param name="Condition">Which of the two it is.</param>
/// <param name="Then">The value when the condition holds.</param>
/// <param name="Else">The value when it does not; null for an undefined one.</param>
internal sealed record ConditionalExpression(TemplateExpression Condition, TemplateExpression Then, TemplateExpression? Else)
    : TemplateExpression;

internal sealed record TestExpression(TemplateExpression Operand, Func<object?, bool> Test) : TemplateExpression;

/// <param name="Function">A filter, a method or a function that every template has.</param>
/// <param name="Target">What the filter or the method is applied to; null for a function.</param>
/// <param name="Arguments">One for each parameter; null takes its default.</param>
/// <param name="IsForEach">Whether it is applied to each element of the target.</param>
internal sealed record FunctionExpression(
    TemplateFunction Function,
    TemplateExpression? Target,
    IReadOnlyList<TemplateExpression?> Arguments,
    bool IsForEach
) : TemplateExpression;

internal sealed record MacroCallExpression(
    string Name,
    IReadOnlyList<TemplateExpression> Arguments,
    IReadOnlyList<NamedArgument> NamedArguments
) : TemplateExpression;

internal sealed record NamedArgument(string Name, TemplateExpression Value);
