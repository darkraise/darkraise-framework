namespace Darkraise.Scripting.Parsing;

internal sealed partial class Parser
{
    // A binding target read directly: an identifier, [array pattern] or {object pattern}. Its names are declared by
    // the caller.
    private Expression ParseBindingTarget(bool lexical)
    {
        switch (_token.Kind)
        {
            case TokenKind.LeftBracket:
            {
                Enter();
                Expression pattern = ParseArrayBindingPattern(lexical);
                Leave();
                return pattern;
            }
            case TokenKind.LeftBrace:
            {
                Enter();
                Expression pattern = ParseObjectBindingPattern(lexical);
                Leave();
                return pattern;
            }
            default:
                return ParseBindingIdentifier(lexical, _function.InAsync);
        }
    }

    // A binding target with an optional default.
    private Expression ParseBindingElement(bool lexical)
    {
        Token start = _token;
        Expression target = ParseBindingTarget(lexical);
        if (!Eat(TokenKind.Assign))
            return target;
        bool allowIn = _allowIn;
        _allowIn = true;
        Expression defaultValue = ParseAssignment();
        _allowIn = allowIn;
        return Finish(new AssignmentPattern(target, defaultValue), start);
    }

    private ArrayPattern ParseArrayBindingPattern(bool lexical)
    {
        Token start = _token;
        Next();
        List<Expression?> elements = [];
        Expression? rest = null;
        while (_token.Kind != TokenKind.RightBracket)
        {
            if (Eat(TokenKind.Comma))
            {
                elements.Add(null);
                continue;
            }
            if (Eat(TokenKind.Ellipsis))
            {
                rest = ParseBindingTarget(lexical);
                if (_token.Kind != TokenKind.RightBracket)
                    throw Error("Rest element must be last element", _token.Start);
                break;
            }
            elements.Add(ParseBindingElement(lexical));
            if (_token.Kind != TokenKind.RightBracket)
                Expect(TokenKind.Comma);
        }
        Next();
        return Finish(new ArrayPattern(elements, rest), start);
    }

    private ObjectPattern ParseObjectBindingPattern(bool lexical)
    {
        Token start = _token;
        Next();
        List<PatternProperty> properties = [];
        Expression? rest = null;
        while (_token.Kind != TokenKind.RightBrace)
        {
            Token propertyStart = _token;
            if (Eat(TokenKind.Ellipsis))
            {
                rest = ParseBindingIdentifier(lexical, _function.InAsync);
                if (_token.Kind != TokenKind.RightBrace)
                    throw Error("Rest element must be last element", _token.Start);
                break;
            }
            Token keyToken = _token;
            (Expression key, bool computed) = ParsePropertyKey();
            Expression value;
            bool shorthand = false;
            if (Eat(TokenKind.Colon))
                value = ParseBindingElement(lexical);
            else
            {
                if (computed || keyToken.Kind != TokenKind.Identifier)
                    throw Unexpected(keyToken.Kind == TokenKind.EscapedKeyword ? keyToken : _token);
                var identifier = new Identifier(keyToken.Value!);
                FinishLike(identifier, key);
                CheckBindingIdentifier(identifier, lexical, _function.InAsync);
                value = identifier;
                shorthand = true;
                if (Eat(TokenKind.Assign))
                {
                    bool allowIn = _allowIn;
                    _allowIn = true;
                    Expression defaultValue = ParseAssignment();
                    _allowIn = allowIn;
                    value = Finish(new AssignmentPattern(identifier, defaultValue), keyToken);
                }
            }
            properties.Add(Finish(new PatternProperty(key, computed, value, shorthand), propertyStart));
            if (_token.Kind != TokenKind.RightBrace)
                Expect(TokenKind.Comma);
        }
        Next();
        return Finish(new ObjectPattern(properties, rest), start);
    }

    private Identifier ParseBindingIdentifier(bool lexical, bool inAsync)
    {
        Token start = _token;
        if (_token.Kind != TokenKind.Identifier)
            throw Unexpected(_token);
        Next();
        Identifier identifier = Finish(new Identifier(start.Value!), start);
        CheckBindingIdentifier(identifier, lexical, inAsync);
        return identifier;
    }

    private void CheckBindingIdentifier(Identifier identifier, bool lexical, bool inAsync)
    {
        string name = identifier.Name;
        if (_function.Strict)
        {
            if (IsStrictReserved(name))
                throw Error("Unexpected strict mode reserved word", identifier);
            if (name is "eval" or "arguments")
                throw Error("Unexpected eval or arguments in strict mode", identifier);
        }
        if (name == "await" && (inAsync || _function.InStaticBlock || _isModule))
            throw Error("Unexpected reserved word", identifier);
        if (name == "yield" && _function.InGenerator)
            throw Error("Unexpected identifier 'yield'", identifier);
        if (lexical && name == "let")
            throw Error("let is disallowed as a lexically bound name", identifier);
    }

    // The expression read before "=" (or before in/of in a for head), as an assignment target: an identifier or a
    // member expression, or an array or object literal read again as a pattern.
    private Expression ToAssignmentTarget(Expression expression, bool inPattern, bool forLoop)
    {
        bool parenthesized = _parenthesized.Contains(expression);
        switch (expression)
        {
            case Identifier identifier:
                CheckAssignableIdentifier(identifier);
                return identifier;
            case MemberExpression:
                return expression;
            case ArrayExpression array when !parenthesized:
            {
                List<Expression?> elements = [];
                Expression? rest = null;
                for (int i = 0; i < array.Elements.Count; i++)
                {
                    Expression? element = array.Elements[i];
                    if (element is SpreadElement spread)
                    {
                        if (i != array.Elements.Count - 1 || _spreadWithComma.Contains(spread))
                            throw Error("Rest element must be last element", spread);
                        if (spread.Argument is AssignmentExpression)
                            throw Error("Invalid destructuring assignment target", spread.Argument);
                        rest = ToAssignmentTarget(spread.Argument, inPattern: true, forLoop);
                    }
                    else
                        elements.Add(element is null ? null : ToAssignmentElement(element, forLoop));
                }
                return FinishLike(new ArrayPattern(elements, rest), array);
            }
            case ObjectExpression obj when !parenthesized:
            {
                List<PatternProperty> properties = [];
                Expression? rest = null;
                for (int i = 0; i < obj.Properties.Count; i++)
                {
                    Node member = obj.Properties[i];
                    if (member is SpreadElement spread)
                    {
                        if (i != obj.Properties.Count - 1 || _spreadWithComma.Contains(spread))
                            throw Error("Rest element must be last element", spread);
                        if (spread.Argument is not (Identifier or MemberExpression))
                            throw Error(
                                "`...` must be followed by an assignable reference in assignment contexts",
                                spread.Argument
                            );
                        rest = ToAssignmentTarget(spread.Argument, inPattern: true, forLoop);
                        continue;
                    }
                    var property = (Property)member;
                    if (property.Kind != PropertyKind.Init || property.Method)
                        throw Error("Invalid destructuring assignment target", property.Value);
                    Expression value = property.Value is AssignmentPattern cover
                        ? cover
                        : ToAssignmentElement(property.Value, forLoop);
                    properties.Add(
                        FinishLike(new PatternProperty(property.Key, property.Computed, value, property.Shorthand), property)
                    );
                }
                return FinishLike(new ObjectPattern(properties, rest), obj);
            }
            case ArrayPattern or ObjectPattern when !parenthesized:
                return expression;
            default:
                throw Error(
                    inPattern ? "Invalid destructuring assignment target"
                        : forLoop ? "Invalid left-hand side in for-loop"
                        : "Invalid left-hand side in assignment",
                    expression
                );
        }
    }

    // An element of an array or object pattern: a target, or a target = default.
    private Expression ToAssignmentElement(Expression element, bool forLoop)
    {
        if (element is AssignmentExpression { Operator: null } assignment && !_parenthesized.Contains(element))
            return FinishLike(new AssignmentPattern(assignment.Target, assignment.Value), assignment);
        return ToAssignmentTarget(element, inPattern: true, forLoop);
    }

    // An arrow function's parameter, read as an expression first: a binding target, with no member expression.
    private Expression ToBindingPattern(Expression expression, bool isAsync)
    {
        bool parenthesized = _parenthesized.Contains(expression);
        if (parenthesized)
            throw Error("Invalid destructuring assignment target", expression);
        switch (expression)
        {
            case Identifier identifier:
                CheckBindingIdentifier(identifier, lexical: false, isAsync);
                return identifier;
            case AssignmentExpression { Operator: null } assignment:
                return FinishLike(
                    new AssignmentPattern(ToBindingPattern(assignment.Target, isAsync), assignment.Value),
                    assignment
                );
            case AssignmentPattern pattern:
                return FinishLike(new AssignmentPattern(ToBindingPattern(pattern.Target, isAsync), pattern.Default), pattern);
            case ArrayExpression or ObjectExpression:
                return ToBindingPattern(ToAssignmentTarget(expression, inPattern: true, forLoop: false), isAsync);
            case ArrayPattern array:
            {
                List<Expression?> elements = [];
                foreach (Expression? element in array.Elements)
                    elements.Add(element is null ? null : ToBindingPattern(element, isAsync));
                Expression? rest = array.Rest is null ? null : ToBindingPattern(array.Rest, isAsync);
                return FinishLike(new ArrayPattern(elements, rest), array);
            }
            case ObjectPattern obj:
            {
                List<PatternProperty> properties = [];
                foreach (PatternProperty property in obj.Properties)
                {
                    properties.Add(
                        FinishLike(
                            new PatternProperty(
                                property.Key,
                                property.Computed,
                                ToBindingPattern(property.Value, isAsync),
                                property.Shorthand
                            ),
                            property
                        )
                    );
                }
                Expression? rest = obj.Rest is null ? null : ToBindingPattern(obj.Rest, isAsync);
                if (rest is not (null or Identifier))
                    throw Error("`...` must be followed by an identifier in declaration contexts", rest);
                return FinishLike(new ObjectPattern(properties, rest), obj);
            }
            default:
                throw Error("Invalid destructuring assignment target", expression);
        }
    }
}
