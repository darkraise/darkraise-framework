namespace Darkraise.Scripting.Parsing;

/// <summary>
/// A node of the syntax tree, with its place in the source. <see cref="Height"/> is 1 above its tallest child; the
/// parser refuses a tree taller than <see cref="ScriptLimits.MaxNesting"/>, so every walk over it is bounded.
/// </summary>
internal abstract class Node
{
    public int Start { get; set; }

    public int End { get; set; }

    public int Line { get; set; }

    public int Column { get; set; }

    public int Height { get; set; }

    // Whether it stands in parentheses of its own.
    public bool IsInParentheses { get; set; }

    // Whether it is a spread that a comma follows, which no rest element may have.
    public bool HasComma { get; set; }

    // Shows the visitor each child in the order of the source.
    public abstract void ShowChildren(NodeVisitor visitor);
}

internal abstract class NodeVisitor
{
    public abstract void Take(Node? child);

    public void Take<T>(List<T> children)
        where T : Node?
    {
        foreach (T child in children)
            Take(child);
    }
}

internal abstract class Statement : Node;

internal abstract class Expression : Node;

internal sealed class ScriptProgram(List<Statement> body, bool strict, Scope scope) : Node
{
    public List<Statement> Body { get; } = body;

    public bool Strict { get; } = strict;

    public Scope Scope { get; } = scope;

    // `this` appears at the top level, outside every function, or in an arrow function there.
    public bool UsesThis { get; set; }

    // Null for a classic script.
    public ModuleSyntax? Module { get; init; }

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Body);
}

internal enum FunctionKind
{
    Normal,
    Arrow,
    Method,
    Getter,
    Setter,
    ClassConstructor,
    DerivedConstructor,
}

internal sealed class FunctionNode(Identifier? name, FunctionKind kind, bool isAsync, bool isGenerator = false) : Node
{
    public Identifier? Name { get; set; } = name;

    public FunctionKind Kind { get; } = kind;

    public bool IsAsync { get; set; } = isAsync;

    public bool IsGenerator { get; } = isGenerator;

    public bool IsArrow => Kind == FunctionKind.Arrow;

    // A module's top level: it has no `arguments` and no return, and its call waits once its functions are made.
    public bool IsModule { get; init; }

    // The code of an eval, compiled as an arrow function that returns its completion value.
    public bool IsEval { get; init; }

    // The variables and functions that an eval of sloppy code declares, which are of the code around it.
    public List<Binding>? EvalVariables { get; set; }

    // Identifiers, patterns, or AssignmentPatterns for those with a default.
    public List<Expression> Parameters { get; } = [];

    // The rest parameter's target: ...args.
    public Expression? Rest { get; set; }

    // A block body, or an arrow function's expression body.
    public BlockStatement? Body { get; set; }

    public Expression? ExpressionBody { get; set; }

    public bool Strict { get; set; }

    // Every parameter is a plain identifier: no default, pattern or rest.
    public bool HasSimpleParameters { get; set; } = true;

    // A parameter has a default or a computed key.
    public bool HasParameterExpressions { get; set; }

    // The parameters and, unless BodyScope holds them, what the body declares at its top level: vars, functions and
    // lexical declarations.
    public Scope Scope { get; set; } = null!;

    // What the body declares, when the parameters contain expressions; null when it declares nothing.
    public Scope? BodyScope { get; set; }

    // A named function expression's own name, in a scope between the outer one and Scope.
    public Scope? NameScope { get; set; }

    // The implicit `arguments` binding, made when a reference to it reaches this function.
    public Binding? ArgumentsBinding { get; set; }

    // An element of `arguments` and the parameter of its place are to be one variable (sloppy code).
    public bool MapsArguments { get; set; }

    // Something is assigned to an element of `arguments`.
    public bool AssignsArguments { get; set; }

    public bool UsesThis { get; set; }

    // An arrow function whose body (or a nested arrow's) uses its outer function's `this`.
    public bool CapturesThis { get; set; }

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Name);
        visitor.Take(Parameters);
        visitor.Take(Rest);
        visitor.Take(Body);
        visitor.Take(ExpressionBody);
    }
}

internal sealed class ClassNode(Identifier? name, Expression? superClass, Scope scope) : Node
{
    public Identifier? Name { get; } = name;

    public Expression? SuperClass { get; } = superClass;

    // Holds the class's inner name binding, when it has a name.
    public Scope Scope { get; } = scope;

    public Binding? InnerBinding { get; set; }

    // In source order: ClassMethod, ClassField and StaticBlock.
    public List<ClassMember> Members { get; } = [];

    public FunctionNode? Constructor { get; set; }

    // The private names, each with the accessor that a second one may complete, or null.
    public Dictionary<string, (MethodKind Kind, bool IsStatic)?> PrivateNames { get; } = new(StringComparer.Ordinal);

    // What sets up a new instance: its body adds the private methods, then the fields. Null when the class has neither.
    public FunctionNode? Initializer { get; set; }

    // Where the class keeps the function of Initializer for its constructor.
    public Binding? InitializerBinding { get; set; }

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Name);
        visitor.Take(SuperClass);
        visitor.Take(Members);
        visitor.Take(Initializer);
    }
}

internal enum MethodKind
{
    Method,
    Getter,
    Setter,
    Constructor,
}

internal abstract class ClassMember(Expression? key, bool computed, bool isStatic) : Node
{
    // Without Computed, a StringLiteral or NumberLiteral; #name for a private member, null for a static block.
    public Expression? Key { get; } = key;

    public bool Computed { get; } = computed;

    public bool IsStatic { get; } = isStatic;

    // The binding of a private member's name.
    public Binding? PrivateName { get; init; }
}

internal sealed class ClassMethod(Expression key, bool computed, bool isStatic, MethodKind kind, FunctionNode function)
    : ClassMember(key, computed, isStatic)
{
    public MethodKind Kind { get; } = kind;

    public FunctionNode Function { get; } = function;

    // Where the class keeps the function of a private method for its instances.
    public Binding? FunctionBinding { get; set; }

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Key);
        visitor.Take(Function);
    }
}

internal sealed class ClassField(Expression key, bool computed, bool isStatic, Expression? value)
    : ClassMember(key, computed, isStatic)
{
    public Expression? Value { get; } = value;

    // Where the class keeps a computed key, which is evaluated once.
    public Binding? KeyBinding { get; init; }

    // A static field's own initializer, whose body is one FieldDefinition; an instance's is the class's.
    public FunctionNode? Initializer { get; set; }

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Key);
        visitor.Take(Initializer);
    }
}

internal sealed class StaticBlock(FunctionNode function) : ClassMember(null, computed: false, isStatic: true)
{
    public FunctionNode Function { get; } = function;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Function);
}

// In an initializer's body: defines the field on `this`.
internal sealed class FieldDefinition(ClassField field) : Statement
{
    public ClassField Field { get; } = field;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Field.Value);
}

// In an initializer's body: gives `this` the private method or accessor.
internal sealed class PrivateMethodDefinition(ClassMethod method) : Statement
{
    public ClassMethod Method { get; } = method;

    public override void ShowChildren(NodeVisitor visitor) { }
}

// Statements.

internal enum DeclarationKind
{
    Var,
    Let,
    Const,
}

internal sealed class VariableDeclaration(DeclarationKind kind, List<VariableDeclarator> declarations) : Statement
{
    public DeclarationKind Kind { get; } = kind;

    public List<VariableDeclarator> Declarations { get; } = declarations;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Declarations);
}

internal sealed class VariableDeclarator(Expression target, Expression? init) : Node
{
    public Expression Target { get; } = target;

    public Expression? Init { get; } = init;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Target);
        visitor.Take(Init);
    }
}

internal sealed class FunctionDeclaration(FunctionNode function) : Statement
{
    public FunctionNode Function { get; } = function;

    // The variable of the function around its block that takes the function when the declaration is run.
    public Binding? Outer { get; set; }

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Function);
}

// export default value: the target is the binding no script can write.
internal sealed class ExportDefaultStatement(Expression value, Identifier target) : Statement
{
    public Expression Value { get; } = value;

    public Identifier Target { get; } = target;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Value);
        visitor.Take(Target);
    }
}

internal sealed class ClassDeclaration(ClassNode @class) : Statement
{
    public ClassNode Class { get; } = @class;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Class);
}

internal sealed class ExpressionStatement(Expression expression) : Statement
{
    public Expression Expression { get; } = expression;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Expression);
}

internal sealed class BlockStatement(List<Statement> body, Scope? scope) : Statement
{
    public List<Statement> Body { get; } = body;

    // Null when the block declares nothing lexical, and for a function body or catch block, whose declarations are in
    // the function's or the catch clause's scope.
    public Scope? Scope { get; } = scope;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Body);
}

internal sealed class EmptyStatement : Statement
{
    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class DebuggerStatement : Statement
{
    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class WithStatement(Expression obj, Statement body, Scope scope) : Statement
{
    public Expression Object { get; } = obj;

    public Statement Body { get; } = body;

    // Holds the object, for the names in the body.
    public Scope Scope { get; } = scope;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Object);
        visitor.Take(Body);
    }
}

internal sealed class IfStatement(Expression test, Statement consequent, Statement? alternate) : Statement
{
    public Expression Test { get; } = test;

    public Statement Consequent { get; } = consequent;

    public Statement? Alternate { get; } = alternate;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Test);
        visitor.Take(Consequent);
        visitor.Take(Alternate);
    }
}

internal sealed class ForStatement(Node? init, Expression? test, Expression? update, Statement body, Scope? scope) : Statement
{
    // A VariableDeclaration or an Expression.
    public Node? Init { get; } = init;

    public Expression? Test { get; } = test;

    public Expression? Update { get; } = update;

    public Statement Body { get; } = body;

    // The let or const declaration's scope: each iteration gets its own copy of its bindings.
    public Scope? Scope { get; } = scope;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Init);
        visitor.Take(Test);
        visitor.Take(Update);
        visitor.Take(Body);
    }
}

internal sealed class ForInOfStatement(bool isOf, Node left, Expression right, Statement body, Scope? scope) : Statement
{
    public bool IsOf { get; } = isOf;

    // for await (… of …).
    public bool IsAwait { get; init; }

    // A VariableDeclaration with one declarator and no initializer, or an assignment target.
    public Node Left { get; } = left;

    public Expression Right { get; } = right;

    public Statement Body { get; } = body;

    public Scope? Scope { get; } = scope;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Left);
        visitor.Take(Right);
        visitor.Take(Body);
    }
}

internal sealed class WhileStatement(Expression test, Statement body) : Statement
{
    public Expression Test { get; } = test;

    public Statement Body { get; } = body;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Test);
        visitor.Take(Body);
    }
}

internal sealed class DoWhileStatement(Statement body, Expression test) : Statement
{
    public Statement Body { get; } = body;

    public Expression Test { get; } = test;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Body);
        visitor.Take(Test);
    }
}

internal sealed class ReturnStatement(Expression? argument) : Statement
{
    public Expression? Argument { get; } = argument;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Argument);
}

internal sealed class BreakStatement(string? label) : Statement
{
    public string? Label { get; } = label;

    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class ContinueStatement(string? label) : Statement
{
    public string? Label { get; } = label;

    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class ThrowStatement(Expression argument) : Statement
{
    public Expression Argument { get; } = argument;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Argument);
}

internal sealed class TryStatement(BlockStatement block, CatchClause? handler, BlockStatement? finalizer) : Statement
{
    public BlockStatement Block { get; } = block;

    public CatchClause? Handler { get; } = handler;

    public BlockStatement? Finalizer { get; } = finalizer;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Block);
        visitor.Take(Handler);
        visitor.Take(Finalizer);
    }
}

internal sealed class CatchClause(Expression? parameter, BlockStatement body, Scope scope) : Node
{
    public Expression? Parameter { get; } = parameter;

    public BlockStatement Body { get; } = body;

    // The parameter's bindings and the block's lexical declarations.
    public Scope Scope { get; } = scope;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Parameter);
        visitor.Take(Body);
    }
}

internal sealed class SwitchStatement(Expression discriminant, List<SwitchCase> cases, Scope? scope) : Statement
{
    public Expression Discriminant { get; } = discriminant;

    public List<SwitchCase> Cases { get; } = cases;

    public Scope? Scope { get; } = scope;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Discriminant);
        visitor.Take(Cases);
    }
}

internal sealed class SwitchCase(Expression? test, List<Statement> consequent) : Node
{
    // Null for default.
    public Expression? Test { get; } = test;

    public List<Statement> Consequent { get; } = consequent;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Test);
        visitor.Take(Consequent);
    }
}

internal sealed class LabeledStatement(string label, Statement body) : Statement
{
    public string Label { get; } = label;

    public Statement Body { get; } = body;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Body);
}

// Expressions.

internal sealed class Identifier(string name) : Expression
{
    public string Name { get; } = name;

    // What the name resolves to; null for a global looked up when the code runs.
    public Binding? Binding { get; set; }

    // The objects asked for the name before the binding, the innermost first: of the `with` statements around it, and of the
    // variables that direct evals made. Null for a name of any other code.
    public Binding[]? Objects { get; set; }

    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class BigIntLiteral(System.Numerics.BigInteger value) : Expression
{
    public System.Numerics.BigInteger Value { get; } = value;

    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class NumberLiteral(double value) : Expression
{
    public double Value { get; } = value;

    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class StringLiteral(string value) : Expression
{
    public string Value { get; } = value;

    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class BooleanLiteral(bool value) : Expression
{
    public bool Value { get; } = value;

    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class NullLiteral : Expression
{
    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class RegExpLiteral(string pattern, string flags) : Expression
{
    public string Pattern { get; } = pattern;

    public string Flags { get; } = flags;

    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class TemplateLiteral(List<string> quasis, List<Expression> expressions) : Expression
{
    // One more than Expressions: the text before, between and after the substitutions.
    public List<string> Quasis { get; } = quasis;

    public List<Expression> Expressions { get; } = expressions;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Expressions);
}

// The array of texts a tagged template gives its function, one per place in the source: its first argument.
internal sealed class TemplateObjectExpression(List<string?> cooked, List<string> raw) : Expression
{
    // Null where the text has an escape that means nothing.
    public List<string?> Cooked { get; } = cooked;

    public List<string> Raw { get; } = raw;

    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class ArrayExpression(List<Expression?> elements) : Expression
{
    // Null for a hole; a SpreadElement for ...x.
    public List<Expression?> Elements { get; } = elements;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Elements);
}

internal enum PropertyKind
{
    Init,
    Get,
    Set,
}

internal sealed class Property(Expression key, bool computed, Expression value, PropertyKind kind) : Node
{
    // Without Computed, a StringLiteral or NumberLiteral.
    public Expression Key { get; } = key;

    public bool Computed { get; } = computed;

    public Expression Value { get; } = value;

    public PropertyKind Kind { get; } = kind;

    public bool Shorthand { get; init; }

    public bool Method { get; init; }

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Key);
        visitor.Take(Value);
    }
}

internal sealed class ObjectExpression(List<Node> properties) : Expression
{
    // Property or SpreadElement.
    public List<Node> Properties { get; } = properties;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Properties);
}

internal sealed class SpreadElement(Expression argument) : Expression
{
    public Expression Argument { get; } = argument;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Argument);
}

internal sealed class FunctionExpression(FunctionNode function) : Expression
{
    public FunctionNode Function { get; } = function;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Function);
}

internal sealed class ClassExpression(ClassNode @class) : Expression
{
    public ClassNode Class { get; } = @class;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Class);
}

internal sealed class ThisExpression : Expression
{
    public override void ShowChildren(NodeVisitor visitor) { }
}

// `super` as the object of a member expression or the callee of a call.
internal sealed class SuperExpression : Expression
{
    public override void ShowChildren(NodeVisitor visitor) { }
}

internal sealed class NewTargetExpression : Expression
{
    public override void ShowChildren(NodeVisitor visitor) { }
}

internal enum UnaryOperator
{
    Minus,
    Plus,
    Not,
    BitwiseNot,
    Typeof,
    Void,
    Delete,
}

internal sealed class UnaryExpression(UnaryOperator @operator, Expression argument) : Expression
{
    public UnaryOperator Operator { get; } = @operator;

    public Expression Argument { get; } = argument;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Argument);
}

internal sealed class UpdateExpression(bool increment, bool prefix, Expression argument) : Expression
{
    public bool Increment { get; } = increment;

    public bool Prefix { get; } = prefix;

    public Expression Argument { get; } = argument;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Argument);
}

internal enum BinaryOperator
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Remainder,
    Exponent,
    ShiftLeft,
    ShiftRight,
    UnsignedShiftRight,
    BitwiseAnd,
    BitwiseOr,
    BitwiseXor,
    Equal,
    NotEqual,
    StrictEqual,
    StrictNotEqual,
    Less,
    Greater,
    LessEqual,
    GreaterEqual,
    In,
    Instanceof,
}

internal sealed class BinaryExpression(BinaryOperator @operator, Expression left, Expression right) : Expression
{
    public BinaryOperator Operator { get; } = @operator;

    public Expression Left { get; } = left;

    public Expression Right { get; } = right;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Left);
        visitor.Take(Right);
    }
}

internal enum LogicalOperator
{
    And,
    Or,
    Coalesce,
}

internal sealed class LogicalExpression(LogicalOperator @operator, Expression left, Expression right) : Expression
{
    public LogicalOperator Operator { get; } = @operator;

    public Expression Left { get; } = left;

    public Expression Right { get; } = right;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Left);
        visitor.Take(Right);
    }
}

internal sealed class AssignmentExpression(BinaryOperator? @operator, Expression target, Expression value) : Expression
{
    // Null for plain =; the operator of a compound assignment (+= is Add).
    public BinaryOperator? Operator { get; } = @operator;

    // The operator of a logical assignment (??= is Coalesce), which assigns only when the target's value calls for it.
    public LogicalOperator? Logical { get; init; }

    // The target is an identifier in parentheses, which gives an anonymous function no name.
    public bool IsParenthesized { get; init; }

    // An Identifier, a MemberExpression or, for plain =, an ArrayPattern or ObjectPattern.
    public Expression Target { get; } = target;

    public Expression Value { get; } = value;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Target);
        visitor.Take(Value);
    }
}

internal sealed class ConditionalExpression(Expression test, Expression consequent, Expression alternate) : Expression
{
    public Expression Test { get; } = test;

    public Expression Consequent { get; } = consequent;

    public Expression Alternate { get; } = alternate;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Test);
        visitor.Take(Consequent);
        visitor.Take(Alternate);
    }
}

internal sealed class CallExpression(Expression callee, List<Expression> arguments, bool optional) : Expression
{
    public Expression Callee { get; } = callee;

    // SpreadElement for ...x.
    public List<Expression> Arguments { get; } = arguments;

    // f?.(): short-circuits the enclosing ChainExpression when the callee is null or undefined.
    public bool Optional { get; } = optional;

    // What the code may contain that the call evaluates when it is one of the real `eval`; null for a call of another name.
    public EvalSyntax? Eval { get; init; }

    // The innermost scope around such a call.
    public Scope? EvalScope { get; set; }

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Callee);
        visitor.Take(Arguments);
    }
}

internal sealed class NewExpression(Expression callee, List<Expression> arguments) : Expression
{
    public Expression Callee { get; } = callee;

    public List<Expression> Arguments { get; } = arguments;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Callee);
        visitor.Take(Arguments);
    }
}

internal sealed class MemberExpression(Expression @object, string? name, Expression? property, bool optional) : Expression
{
    public Expression Object { get; } = @object;

    // o.name; null when computed.
    public string? Name { get; } = name;

    // o[property]; null for o.name.
    public Expression? Property { get; } = property;

    public bool Computed => Property is not null;

    // o.#x, whose Name is the text; bound as an identifier is.
    public Identifier? PrivateName { get; init; }

    // o?.x: short-circuits the enclosing ChainExpression when the object is null or undefined.
    public bool Optional { get; } = optional;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Object);
        visitor.Take(PrivateName ?? Property);
    }
}

// import(specifier, options)
internal sealed class ImportCall(Expression specifier, Expression? options) : Expression
{
    public Expression Specifier { get; } = specifier;

    public Expression? Options { get; } = options;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Specifier);
        visitor.Take(Options);
    }
}

// import.meta: the module function's parameter, read as a value, so that it is no assignment's target.
internal sealed class ImportMetaExpression(Identifier parameter) : Expression
{
    public Identifier Parameter { get; } = parameter;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Parameter);
}

// #x in o
internal sealed class PrivateInExpression(Identifier name, Expression @object) : Expression
{
    public Identifier Name { get; } = name;

    public Expression Object { get; } = @object;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Name);
        visitor.Take(Object);
    }
}

// The extent of an optional chain: where a short-circuited ?. lands with undefined.
internal sealed class ChainExpression(Expression expression) : Expression
{
    public Expression Expression { get; } = expression;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Expression);
}

internal sealed class SequenceExpression(List<Expression> expressions) : Expression
{
    public List<Expression> Expressions { get; } = expressions;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Expressions);
}

internal sealed class AwaitExpression(Expression argument) : Expression
{
    public Expression Argument { get; } = argument;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Argument);
}

// yield or, delegating, yield*, which always has an argument.
internal sealed class YieldExpression(Expression? argument, bool delegates) : Expression
{
    public Expression? Argument { get; } = argument;

    public bool Delegates { get; } = delegates;

    public override void ShowChildren(NodeVisitor visitor) => visitor.Take(Argument);
}

// Patterns: binding and assignment targets.

internal sealed class ArrayPattern(List<Expression?> elements, Expression? rest) : Expression
{
    // Null for a hole; each a target, or an AssignmentPattern for one with a default.
    public List<Expression?> Elements { get; } = elements;

    public Expression? Rest { get; } = rest;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Elements);
        visitor.Take(Rest);
    }
}

internal sealed class PatternProperty(Expression key, bool computed, Expression value, bool shorthand) : Node
{
    public Expression Key { get; } = key;

    public bool Computed { get; } = computed;

    public Expression Value { get; } = value;

    public bool Shorthand { get; } = shorthand;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Key);
        visitor.Take(Value);
    }
}

internal sealed class ObjectPattern(List<PatternProperty> properties, Expression? rest) : Expression
{
    public List<PatternProperty> Properties { get; } = properties;

    public Expression? Rest { get; } = rest;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Properties);
        visitor.Take(Rest);
    }
}

internal sealed class AssignmentPattern(Expression target, Expression @default) : Expression
{
    public Expression Target { get; } = target;

    public Expression Default { get; } = @default;

    public override void ShowChildren(NodeVisitor visitor)
    {
        visitor.Take(Target);
        visitor.Take(Default);
    }
}
