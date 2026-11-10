namespace Darkraise.Games.DontStarve.Lua;

internal abstract class LuaNode
{
    public int Line { get; init; }

    public int Column { get; init; }

    public int EndLine { get; set; }

    public int EndColumn { get; set; }
}

internal abstract class LuaExpression : LuaNode;

internal abstract class LuaStatement : LuaNode;

internal sealed class LuaBlock : LuaNode
{
    public List<LuaStatement> Statements { get; } = [];

    /// <summary>The block's closing keyword was missing: the block ran to the end of the text or, on a re-parse
    /// after one, to a statement start in column 0.</summary>
    public bool Unclosed { get; set; }

    /// <summary>The block was still open when the text ended.</summary>
    public bool ReachesEnd { get; set; }
}

internal sealed class LuaChunk
{
    public required LuaBlock Body { get; init; }

    public required List<LuaComment> Comments { get; init; }

    public required List<LuaErrorStatement> Errors { get; init; }

    /// <summary>Where a long comment or long string still open at the end of the text opened, or null.</summary>
    internal (int Line, int Column, bool IsComment)? UnfinishedLongBracket { get; init; }
}

internal sealed class NilExpression : LuaExpression;

internal sealed class TrueExpression : LuaExpression;

internal sealed class FalseExpression : LuaExpression;

internal sealed class VarargExpression : LuaExpression;

internal sealed class NumberExpression : LuaExpression
{
    public required string Text { get; init; }
}

internal sealed class StringExpression : LuaExpression
{
    public required string Value { get; init; }
}

internal sealed class NameExpression : LuaExpression
{
    public required string Name { get; init; }
}

internal sealed class MemberExpression : LuaExpression
{
    public required LuaExpression Target { get; init; }

    public required string Name { get; init; }
}

internal sealed class IndexExpression : LuaExpression
{
    public required LuaExpression Target { get; init; }

    public required LuaExpression Key { get; init; }
}

internal sealed class CallExpression : LuaExpression
{
    public required LuaExpression Callee { get; init; }

    public required List<LuaExpression> Arguments { get; init; }
}

internal sealed class MethodCallExpression : LuaExpression
{
    public required LuaExpression Receiver { get; init; }

    public required string Method { get; init; }

    public required List<LuaExpression> Arguments { get; init; }
}

internal sealed class FunctionExpression : LuaExpression
{
    /// <summary>The declared parameters; a method's implicit self comes first.</summary>
    public required List<string> Parameters { get; init; }

    public required bool IsVararg { get; init; }

    public required LuaBlock Body { get; init; }

    /// <summary>The position just past the closing ')' of the parameter list.</summary>
    public required int BodyLine { get; init; }

    public required int BodyColumn { get; init; }
}

internal sealed class TableField
{
    public string? Name { get; init; }

    public LuaExpression? Key { get; init; }

    public required LuaExpression Value { get; init; }
}

internal sealed class TableExpression : LuaExpression
{
    public required List<TableField> Fields { get; init; }
}

internal sealed class BinaryExpression : LuaExpression
{
    public required LuaTokenKind Operator { get; init; }

    public required LuaExpression Left { get; init; }

    public required LuaExpression Right { get; init; }
}

internal sealed class UnaryExpression : LuaExpression
{
    public required LuaTokenKind Operator { get; init; }

    public required LuaExpression Operand { get; init; }
}

internal sealed class ParenExpression : LuaExpression
{
    public required LuaExpression Inner { get; init; }
}

internal sealed class LocalStatement : LuaStatement
{
    public required List<string> Names { get; init; }

    public required List<LuaExpression> Values { get; init; }
}

internal sealed class LocalFunctionStatement : LuaStatement
{
    public required string Name { get; init; }

    public required FunctionExpression Function { get; init; }
}

internal sealed class FunctionStatement : LuaStatement
{
    public required List<string> NamePath { get; init; }

    public required bool IsMethod { get; init; }

    public required FunctionExpression Function { get; init; }
}

internal sealed class AssignStatement : LuaStatement
{
    public required List<LuaExpression> Targets { get; init; }

    public required List<LuaExpression> Values { get; init; }
}

internal sealed class CallStatement : LuaStatement
{
    public required LuaExpression Call { get; init; }
}

internal sealed class DoStatement : LuaStatement
{
    public required LuaBlock Body { get; init; }
}

internal sealed class WhileStatement : LuaStatement
{
    public required LuaExpression Condition { get; init; }

    public required LuaBlock Body { get; init; }
}

internal sealed class RepeatStatement : LuaStatement
{
    public required LuaBlock Body { get; init; }

    public required LuaExpression Condition { get; init; }
}

internal sealed class IfClause
{
    public required LuaExpression Condition { get; init; }

    public required LuaBlock Body { get; init; }
}

internal sealed class IfStatement : LuaStatement
{
    public required List<IfClause> Clauses { get; init; }

    public LuaBlock? Else { get; init; }
}

internal sealed class NumericForStatement : LuaStatement
{
    public required string Variable { get; init; }

    public required LuaExpression Start { get; init; }

    public required LuaExpression Limit { get; init; }

    public LuaExpression? Step { get; init; }

    public required LuaBlock Body { get; init; }
}

internal sealed class GenericForStatement : LuaStatement
{
    public required List<string> Names { get; init; }

    public required List<LuaExpression> Iterators { get; init; }

    public required LuaBlock Body { get; init; }
}

internal sealed class ReturnStatement : LuaStatement
{
    public required List<LuaExpression> Values { get; init; }
}

internal sealed class BreakStatement : LuaStatement;

/// <summary>A statement that did not parse, covering its tokens up to the point parsing resumed.</summary>
internal sealed class LuaErrorStatement : LuaStatement
{
    public required string Message { get; init; }
}
